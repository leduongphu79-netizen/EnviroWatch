namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>
/// Ba vai trò cố định, mỗi tài khoản đúng một vai trò, quan hệ bao hàm <c>admin ⊇ developer ⊇ user</c> (design §7.1).
/// Chuỗi giống hệt CHECK của cột <c>users.role</c>.
/// </summary>
public static class Roles
{
    public const string User = "user";
    public const string Developer = "developer";
    public const string Admin = "admin";

    public static IReadOnlyList<string> All { get; } = [User, Developer, Admin];

    /// <summary>Phân biệt hoa thường: <c>"Admin"</c> không phải vai trò.</summary>
    public static bool IsValid(string? role) => role is User or Developer or Admin;
}
