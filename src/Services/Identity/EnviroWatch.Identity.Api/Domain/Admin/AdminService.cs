using EnviroWatch.Identity.Api.Domain.Accounts;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Identity.Api.Domain.Admin;

/// <summary>
/// Admin tối thiểu (design §2.1, §7.4): liệt kê, vô hiệu hóa, kích hoạt lại. Không tự sửa chính mình, không sửa admin khác qua
/// API (tranh chấp giữa admin giải bằng CLI). Vô hiệu hóa thì tăng <c>token_version</c> và thu hồi mọi refresh token, nên có
/// hiệu lực ngay ở Identity; ở Gateway / Environmental (khi bật JWT) là sau tối đa một vòng đời access token.
/// </summary>
public sealed class AdminService
{
    public const int MaxPageSize = 100;

    private readonly IUserStore _users;
    private readonly IRefreshTokenStore _refreshTokens;
    private readonly TimeProvider _time;
    private readonly ILogger<AdminService> _log;

    public AdminService(IUserStore users, IRefreshTokenStore refreshTokens, TimeProvider time, ILogger<AdminService> log)
    {
        _users = users;
        _refreshTokens = refreshTokens;
        _time = time;
        _log = log;
    }

    public Task<UserPage> ListUsersAsync(UserQuery query, CancellationToken ct) => _users.ListAsync(query, ct);

    public async Task<Result<UserAccount>> DisableAsync(Guid adminId, Guid targetId, string? reason, CancellationToken ct)
    {
        string? cleanReason = null;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            if (!TextRules.TryNormalizeReason(reason, out var r))
            {
                return IdentityError.InvalidReason;
            }

            cleanReason = r;
        }

        var target = await _users.FindByIdAsync(targetId, ct);
        var guard = Guard(adminId, target);
        if (guard != IdentityError.None)
        {
            return guard;
        }

        var now = _time.GetUtcNow();
        var updated = await _users.SetStatusAsync(targetId, AccountStatus.Disabled, adminId, cleanReason, now, ct);
        if (updated is null)
        {
            return IdentityError.UserNotFound;
        }

        var revoked = await _refreshTokens.RevokeAllForUserAsync(targetId, RevokeReasons.Disabled, now, ct);
        _log.LogInformation("User {UserId} disabled by {AdminId} ({Count} refresh token(s) revoked)", targetId, adminId, revoked);
        return updated;
    }

    public async Task<Result<UserAccount>> EnableAsync(Guid adminId, Guid targetId, CancellationToken ct)
    {
        var target = await _users.FindByIdAsync(targetId, ct);
        var guard = Guard(adminId, target);
        if (guard != IdentityError.None)
        {
            return guard;
        }

        var updated = await _users.SetStatusAsync(targetId, AccountStatus.Active, null, null, _time.GetUtcNow(), ct);
        if (updated is null)
        {
            return IdentityError.UserNotFound;
        }

        _log.LogInformation("User {UserId} enabled by {AdminId}", targetId, adminId);
        return updated;
    }

    /// <summary>
    /// Tầng 2: cấp / thu vai trò developer (design §2.2). Chỉ nhận <c>user</c> / <c>developer</c>: <c>admin</c> chỉ cấp được bằng CLI
    /// (§7.2), nên một admin không tạo thêm admin qua API. Đổi vai trò tăng <c>token_version</c>: token cũ hết dùng ở Identity ngay; lần
    /// refresh kế tiếp phát token mang vai trò mới (không cần thu hồi refresh token).
    /// </summary>
    public async Task<Result<UserAccount>> SetRoleAsync(Guid adminId, Guid targetId, string? role, CancellationToken ct)
    {
        if (role is not (Roles.User or Roles.Developer))
        {
            return IdentityError.InvalidRole;
        }

        var target = await _users.FindByIdAsync(targetId, ct);
        var guard = Guard(adminId, target);
        if (guard != IdentityError.None)
        {
            return guard;
        }

        var updated = await _users.SetRoleAsync(targetId, role, _time.GetUtcNow(), ct);
        if (updated is null)
        {
            return IdentityError.UserNotFound;
        }

        _log.LogInformation("Role of user {UserId} set to {Role} by {AdminId}", targetId, role, adminId);
        return updated;
    }

    private static IdentityError Guard(Guid adminId, UserAccount? target)
    {
        if (target is null)
        {
            return IdentityError.UserNotFound;
        }

        if (target.Id == adminId)
        {
            return IdentityError.CannotModifySelf;
        }

        return target.Role == Roles.Admin ? IdentityError.CannotModifyAdmin : IdentityError.None;
    }
}
