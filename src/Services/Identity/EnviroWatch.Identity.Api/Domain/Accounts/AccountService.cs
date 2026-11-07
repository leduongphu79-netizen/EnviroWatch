using EnviroWatch.Identity.Api.Domain.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Domain.Accounts;

public sealed record TokenPair(string AccessToken, DateTimeOffset AccessExpiresAt, string RefreshToken, DateTimeOffset RefreshExpiresAt);

public sealed record SessionResult(UserAccount User, TokenPair Tokens);

/// <summary>
/// Đăng ký, đăng nhập, refresh, logout, đổi mật khẩu, đổi tên (design §4–§6). Không biết gì về HTTP.
/// </summary>
/// <remarks>
/// Log: chỉ email đã che (<see cref="EmailMask"/>) và Guid. Không bao giờ mật khẩu, hash, token. Lý do thật của lỗi đăng nhập
/// (<c>unknown-email</c> / <c>bad-password</c>) chỉ nằm trong log, phản hồi luôn giống nhau.
/// </remarks>
public sealed class AccountService
{
    private readonly IUserStore _users;
    private readonly IRefreshTokenStore _refreshTokens;
    private readonly ILoginThrottleStore _throttle;
    private readonly IPasswordHasher _hasher;
    private readonly ITokenIssuer _tokens;
    private readonly ISecretGenerator _secrets;
    private readonly RefreshTokenOptions _refreshOptions;
    private readonly LoginThrottlePolicy _policy;
    private readonly TimeProvider _time;
    private readonly ILogger<AccountService> _log;

    public AccountService(
        IUserStore users,
        IRefreshTokenStore refreshTokens,
        ILoginThrottleStore throttle,
        IPasswordHasher hasher,
        ITokenIssuer tokens,
        ISecretGenerator secrets,
        IOptions<IdentityServiceOptions> options,
        TimeProvider time,
        ILogger<AccountService> log)
    {
        _users = users;
        _refreshTokens = refreshTokens;
        _throttle = throttle;
        _hasher = hasher;
        _tokens = tokens;
        _secrets = secrets;
        _refreshOptions = options.Value.RefreshToken;
        _policy = new LoginThrottlePolicy(options.Value.LoginThrottle);
        _time = time;
        _log = log;
    }

    /// <summary>Vai trò LUÔN là <see cref="Roles.User"/>: không có tham số vai trò nào, nên client không leo quyền được (design §7.3).</summary>
    public async Task<Result<UserAccount>> RegisterAsync(string? email, string? password, string? displayName, CancellationToken ct)
    {
        if (!EmailAddressRules.TryNormalize(email, out var normalizedEmail))
        {
            return IdentityError.InvalidEmail;
        }

        if (!TextRules.TryNormalizeDisplayName(displayName, out var name))
        {
            return IdentityError.InvalidDisplayName;
        }

        if (!PasswordPolicy.TryPrepare(password, out var prepared) || !PasswordPolicy.IsAcceptable(prepared, normalizedEmail))
        {
            return IdentityError.InvalidPassword;
        }

        var now = _time.GetUtcNow();
        var user = new UserAccount(
            Guid.NewGuid(), normalizedEmail, name, _hasher.Hash(prepared), Roles.User, AccountStatus.Active,
            TokenVersion: 0, Version: 1, now, now, DisabledAt: null, DisabledBy: null, DisabledReason: null);

        if (!await _users.TryCreateAsync(user, ct))
        {
            _log.LogInformation("Registration rejected for {Email}: address already registered", EmailMask.Mask(normalizedEmail));
            return IdentityError.EmailTaken;
        }

        _log.LogInformation("User {UserId} registered ({Email})", user.Id, EmailMask.Mask(normalizedEmail));
        return user;
    }

    public async Task<Result<SessionResult>> LoginAsync(string? email, string? password, CancellationToken ct)
    {
        var lookup = EmailAddressRules.NormalizeForLookup(email);
        var key = LoginThrottlePolicy.KeyFor(lookup);
        var now = _time.GetUtcNow();

        // Đang khóa thì KHÔNG kiểm mật khẩu, kể cả mật khẩu đúng: kiểm thì khóa vô dụng (design §5.3).
        if (LoginThrottlePolicy.RetryAfter(await _throttle.GetAsync(key, ct), now) is { } wait)
        {
            _log.LogInformation("Login throttled for {Email}, retry after {RetryAfterSeconds}s", EmailMask.Mask(lookup), (int)Math.Ceiling(wait.TotalSeconds));
            return Result<SessionResult>.Fail(IdentityError.TooManyAttempts, wait);
        }

        var user = EmailAddressRules.TryNormalize(email, out var normalized) ? await _users.FindByEmailAsync(normalized, ct) : null;
        var prepared = PasswordPolicy.TryPrepare(password, out var candidate);

        // Đúng MỘT phép kiểm cho mọi nhánh: không có user / mật khẩu rác → hasher kiểm trên hash giả (design §5.2), để thời gian
        // phản hồi không cho biết email có tồn tại.
        var verified = _hasher.Verify(prepared ? candidate : string.Empty, prepared ? user?.PasswordHash : null);
        if (!verified || user is null)
        {
            await _throttle.RecordFailureAsync(key, state => _policy.RegisterFailure(state, now), now, ct);
            _log.LogInformation("Login failed ({Reason}) for {Email}", user is null ? "unknown-email" : "bad-password", EmailMask.Mask(lookup));
            return IdentityError.InvalidCredentials;
        }

        await _throttle.ClearAsync(key, ct);

        // Chỉ người có mật khẩu đúng mới biết tài khoản bị vô hiệu hóa (design §5.1).
        if (!user.IsActive)
        {
            _log.LogInformation("Login refused for disabled user {UserId}", user.Id);
            return IdentityError.AccountDisabled;
        }

        if (_hasher.NeedsRehash(user.PasswordHash))
        {
            await _users.UpdatePasswordHashAsync(user.Id, _hasher.Hash(candidate), bumpTokenVersion: false, now, ct);
            _log.LogInformation("Password hash of user {UserId} upgraded to the configured work factor", user.Id);
        }

        var tokens = await StartSessionAsync(user, now, ct);
        _log.LogInformation("Login succeeded for {UserId}", user.Id);
        return new SessionResult(user, tokens);
    }

    public async Task<Result<SessionResult>> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (!RefreshTokenFormat.IsWellFormed(refreshToken))
        {
            return IdentityError.InvalidRefreshToken;
        }

        var hash = RefreshTokenFormat.Hash(refreshToken!);
        var now = _time.GetUtcNow();
        var current = await _refreshTokens.FindAsync(hash, ct);
        if (current is null)
        {
            return IdentityError.InvalidRefreshToken;
        }

        if (!current.IsActiveAt(now))
        {
            await RevokeOnReuseAsync(current, now, ct);
            return IdentityError.InvalidRefreshToken;
        }

        var user = await _users.FindByIdAsync(current.UserId, ct);
        if (user is null || !user.IsActive)
        {
            await _refreshTokens.RevokeAllForUserAsync(current.UserId, RevokeReasons.Disabled, now, ct);
            return IdentityError.InvalidRefreshToken;
        }

        var next = RefreshTokenFormat.Create(_secrets);
        var rotated = await _refreshTokens.RotateAsync(hash, Guid.NewGuid(), RefreshTokenFormat.Hash(next), now, _refreshOptions.SlidingLifetime, ct);
        if (rotated is null)
        {
            // Thua một yêu cầu song song dùng cùng token (nó vừa xoay xong): đối xử như dùng lại.
            if (await _refreshTokens.FindAsync(hash, ct) is { } raced)
            {
                await RevokeOnReuseAsync(raced, now, ct);
            }

            return IdentityError.InvalidRefreshToken;
        }

        var access = _tokens.Issue(user, now);
        return new SessionResult(user, new TokenPair(access.Token, access.ExpiresAt, next, rotated.ExpiresAt));
    }

    /// <summary>Luôn "thành công" với caller (endpoint trả 204): không cho biết token có hợp lệ hay không.</summary>
    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (!RefreshTokenFormat.IsWellFormed(refreshToken))
        {
            return;
        }

        var record = await _refreshTokens.FindAsync(RefreshTokenFormat.Hash(refreshToken!), ct);
        if (record is null)
        {
            return;
        }

        var revoked = await _refreshTokens.RevokeFamilyAsync(record.FamilyId, RevokeReasons.Logout, _time.GetUtcNow(), ct);
        if (revoked > 0)
        {
            _log.LogInformation("User {UserId} logged out ({Count} refresh token(s) revoked)", record.UserId, revoked);
        }
    }

    public async Task<Result<UserAccount>> UpdateDisplayNameAsync(Guid userId, string? displayName, CancellationToken ct)
    {
        if (!TextRules.TryNormalizeDisplayName(displayName, out var name))
        {
            return IdentityError.InvalidDisplayName;
        }

        var updated = await _users.UpdateDisplayNameAsync(userId, name, _time.GetUtcNow(), ct);
        return updated is null ? IdentityError.Unauthorized : updated;
    }

    /// <summary>
    /// Đổi mật khẩu: kiểm mật khẩu hiện tại qua CÙNG throttle với đăng nhập (người cầm access token bị đánh cắp không dò được
    /// mật khẩu ở đây), rồi tăng <c>token_version</c> và thu hồi mọi refresh token — mọi phiên khác bị đăng xuất.
    /// </summary>
    public async Task<Result<UserAccount>> ChangePasswordAsync(Guid userId, string? currentPassword, string? newPassword, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(userId, ct);
        if (user is null)
        {
            return IdentityError.Unauthorized;
        }

        var key = LoginThrottlePolicy.KeyFor(user.Email);
        var now = _time.GetUtcNow();
        if (LoginThrottlePolicy.RetryAfter(await _throttle.GetAsync(key, ct), now) is { } wait)
        {
            return Result<UserAccount>.Fail(IdentityError.TooManyAttempts, wait);
        }

        var prepared = PasswordPolicy.TryPrepare(currentPassword, out var current);
        if (!_hasher.Verify(prepared ? current : string.Empty, prepared ? user.PasswordHash : null))
        {
            await _throttle.RecordFailureAsync(key, state => _policy.RegisterFailure(state, now), now, ct);
            _log.LogInformation("Password change refused for {UserId}: current password incorrect", user.Id);
            return IdentityError.InvalidCurrentPassword;
        }

        await _throttle.ClearAsync(key, ct);

        if (!PasswordPolicy.TryPrepare(newPassword, out var next) || !PasswordPolicy.IsAcceptable(next, user.Email))
        {
            return IdentityError.InvalidPassword;
        }

        await _users.UpdatePasswordHashAsync(user.Id, _hasher.Hash(next), bumpTokenVersion: true, now, ct);
        var revoked = await _refreshTokens.RevokeAllForUserAsync(user.Id, RevokeReasons.PasswordChanged, now, ct);
        _log.LogInformation("Password changed for {UserId} ({Count} refresh token(s) revoked)", user.Id, revoked);
        return user;
    }

    private async Task<TokenPair> StartSessionAsync(UserAccount user, DateTimeOffset now, CancellationToken ct)
    {
        var access = _tokens.Issue(user, now);
        var refresh = RefreshTokenFormat.Create(_secrets);
        var familyExpiresAt = now + _refreshOptions.AbsoluteLifetime;
        var expiresAt = Min(now + _refreshOptions.SlidingLifetime, familyExpiresAt);

        await _refreshTokens.CreateAsync(
            new RefreshTokenRecord(Guid.NewGuid(), user.Id, Guid.NewGuid(), RefreshTokenFormat.Hash(refresh), now, expiresAt, familyExpiresAt, null, null),
            ct);

        return new TokenPair(access.Token, access.ExpiresAt, refresh, expiresAt);
    }

    /// <summary>
    /// Token đã bị XOAY mà vẫn được trình lại = có hai bên cùng giữ nó, tức là có thể đã bị đánh cắp: thu hồi cả họ VÀ tăng
    /// <c>token_version</c> (design §6.4, chủ dự án duyệt sau Bước 3b) — kẻ cắp có thể đang giữ access token cấp từ họ đó, nên mọi access
    /// token của user bị Identity từ chối ngay, không chờ hết hạn. Đánh đổi: user bị đăng xuất khỏi mọi thiết bị. Token hết hạn / đã logout
    /// thì chỉ bị từ chối (logout KHÔNG tăng token_version — đánh đổi có chủ đích, access token sống tối đa một vòng đời).
    /// </summary>
    private async Task RevokeOnReuseAsync(RefreshTokenRecord record, DateTimeOffset now, CancellationToken ct)
    {
        if (record.RevokedReason != RevokeReasons.Rotated)
        {
            return;
        }

        var revoked = await _refreshTokens.RevokeFamilyAsync(record.FamilyId, RevokeReasons.ReuseDetected, now, ct);
        await _users.BumpTokenVersionAsync(record.UserId, now, ct);
        _log.LogWarning(
            "Refresh token reuse detected for user {UserId}: family {FamilyId} revoked ({Count} active token(s)), access tokens invalidated",
            record.UserId, record.FamilyId, revoked);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a <= b ? a : b;
}
