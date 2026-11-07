using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Subscriptions;

namespace EnviroWatch.Identity.Api.Domain;

// Các cổng lưu trữ của Domain. Hai cài đặt cho mỗi cổng: Postgres (Data/) và in-memory (Domain/InMemory/) với CÙNG ngữ nghĩa
// (UNIQUE, xoay vòng nguyên tử, giới hạn số lượng), để test logic nhanh và test Postgres kiểm SQL thật.

public interface IUserStore
{
    /// <summary><c>false</c> = email đã có (bắt bằng UNIQUE, không SELECT trước: hai đăng ký song song cùng qua được bước kiểm).</summary>
    Task<bool> TryCreateAsync(UserAccount user, CancellationToken ct);

    Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken ct);

    Task<UserAccount?> FindByEmailAsync(string normalizedEmail, CancellationToken ct);

    /// <summary>Tăng <c>version</c> (Notification dùng tên hiển thị).</summary>
    Task<UserAccount?> UpdateDisplayNameAsync(Guid id, string displayName, DateTimeOffset now, CancellationToken ct);

    /// <summary><paramref name="bumpTokenVersion"/> = true khi người dùng đổi mật khẩu; false khi chỉ băm lại để nâng work factor.</summary>
    Task<bool> UpdatePasswordHashAsync(Guid id, string passwordHash, bool bumpTokenVersion, DateTimeOffset now, CancellationToken ct);

    /// <summary>Đổi trạng thái; vô hiệu hóa thì tăng <c>token_version</c>. Không đổi gì nếu đã ở trạng thái đó. <c>null</c> = không có user.</summary>
    Task<UserAccount?> SetStatusAsync(Guid id, string status, Guid? changedBy, string? reason, DateTimeOffset now, CancellationToken ct);

    /// <summary>Đổi vai trò, tăng <c>token_version</c> nếu thực sự đổi. <c>null</c> = không có user.</summary>
    Task<UserAccount?> SetRoleAsync(Guid id, string role, DateTimeOffset now, CancellationToken ct);

    /// <summary>Tăng <c>token_version</c>: mọi access token đang lưu hành của user bị Identity từ chối ngay. <c>false</c> = không có user.</summary>
    Task<bool> BumpTokenVersionAsync(Guid id, DateTimeOffset now, CancellationToken ct);

    Task<UserPage> ListAsync(UserQuery query, CancellationToken ct);
}

public sealed record UserQuery(int Page, int PageSize, string? Role, string? Status);

public sealed record UserPage(IReadOnlyList<UserAccount> Items, int Page, int PageSize, long Total);

/// <param name="FamilyExpiresAt">Hạn tuyệt đối của cả họ (tính từ lần đăng nhập); xoay vòng không kéo dài được.</param>
public sealed record RefreshTokenRecord(
    Guid Id,
    Guid UserId,
    Guid FamilyId,
    byte[] TokenHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset FamilyExpiresAt,
    DateTimeOffset? RevokedAt,
    string? RevokedReason)
{
    public bool IsActiveAt(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now && FamilyExpiresAt > now;
}

/// <summary>Giá trị cột <c>refresh_tokens.revoked_reason</c> (khớp CHECK trong bootstrapper).</summary>
public static class RevokeReasons
{
    public const string Rotated = "rotated";
    public const string Logout = "logout";
    public const string ReuseDetected = "reuse-detected";
    public const string PasswordChanged = "password-changed";
    public const string Disabled = "disabled";
    public const string RoleChanged = "role-changed";
}

public interface IRefreshTokenStore
{
    Task CreateAsync(RefreshTokenRecord token, CancellationToken ct);

    Task<RefreshTokenRecord?> FindAsync(byte[] tokenHash, CancellationToken ct);

    /// <summary>
    /// NGUYÊN TỬ: thu hồi token được trình (chỉ khi còn hiệu lực lúc <paramref name="now"/>) và chèn token thay thế cùng họ,
    /// hạn = min(now + sliding, hạn họ). <c>null</c> = token không còn hiệu lực (kể cả vì một yêu cầu song song vừa xoay nó).
    /// </summary>
    Task<RefreshTokenRecord?> RotateAsync(
        byte[] presentedHash, Guid newId, byte[] newHash, DateTimeOffset now, TimeSpan slidingLifetime, CancellationToken ct);

    Task<int> RevokeFamilyAsync(Guid familyId, string reason, DateTimeOffset now, CancellationToken ct);

    Task<int> RevokeAllForUserAsync(Guid userId, string reason, DateTimeOffset now, CancellationToken ct);

    /// <summary>Xóa token đã hết hạn trước mốc. Token đã thu hồi nhưng chưa hết hạn được GIỮ để còn phát hiện dùng lại.</summary>
    Task<int> DeleteExpiredAsync(DateTimeOffset before, CancellationToken ct);
}

public interface ILoginThrottleStore
{
    Task<ThrottleState?> GetAsync(byte[] key, CancellationToken ct);

    /// <summary>NGUYÊN TỬ: đọc trạng thái hiện tại (khóa dòng), tính <paramref name="next"/>, ghi lại. Yêu cầu song song không đếm sót.</summary>
    Task<ThrottleState> RecordFailureAsync(byte[] key, Func<ThrottleState?, ThrottleState> next, DateTimeOffset now, CancellationToken ct);

    Task ClearAsync(byte[] key, CancellationToken ct);

    Task<int> DeleteStaleAsync(DateTimeOffset lastFailureBefore, CancellationToken ct);
}

public interface ISubscriptionStore
{
    Task<IReadOnlyList<UserSubscription>> ListAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Tạo hoặc cập nhật subscription (user, vùng). Giới hạn <paramref name="maxPerUser"/> chỉ áp khi TẠO; kiểm và chèn trong
    /// cùng transaction có khóa dòng user, nên yêu cầu song song không vượt được. Tăng <c>users.version</c>.
    /// </summary>
    Task<UpsertOutcome> UpsertAsync(
        Guid userId, Guid regionId, string minSeverity, IReadOnlyList<Guid>? ruleIds, bool enabled,
        int maxPerUser, DateTimeOffset now, CancellationToken ct);

    /// <summary><c>false</c> = người này không có subscription cho vùng đó. Tăng <c>users.version</c> khi xóa được.</summary>
    Task<bool> DeleteAsync(Guid userId, Guid regionId, CancellationToken ct);
}

public enum UpsertStatus
{
    Created,
    Updated,
    LimitReached,
    UserMissing,
}

public sealed record UpsertOutcome(UpsertStatus Status, UserSubscription? Subscription);
