namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>Một dòng <c>users</c>. KHÔNG bao giờ được serialize ra phản hồi (có <see cref="PasswordHash"/>): Hosting dùng DTO riêng.</summary>
/// <param name="TokenVersion">Tăng khi đổi mật khẩu / vai trò / vô hiệu hóa; access token mang claim <c>tv</c> cũ bị từ chối (design §6.3).</param>
/// <param name="Version">Tăng khi dữ liệu mà Notification cần đổi (tên, trạng thái, subscription) — dành cho event Phase 2 (design §9).</param>
public sealed record UserAccount(
    Guid Id,
    string Email,
    string DisplayName,
    string PasswordHash,
    string Role,
    string Status,
    int TokenVersion,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DisabledAt,
    Guid? DisabledBy,
    string? DisabledReason)
{
    public bool IsActive => Status == AccountStatus.Active;
}
