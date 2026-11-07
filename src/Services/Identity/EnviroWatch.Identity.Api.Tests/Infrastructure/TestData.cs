using System.Security.Cryptography;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>
/// Dữ liệu dùng chung. Mật khẩu dưới đây là của tài khoản TEST tạo trong DB tạm, không phải bí mật. Khóa ký JWT KHÔNG có ở đây:
/// mỗi factory sinh khóa ngẫu nhiên lúc chạy (<see cref="NewSigningKey"/>).
/// </summary>
public static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 7, 8, 0, 0, TimeSpan.Zero);

    public const string Password = "correct horse battery staple";

    public const string OtherPassword = "purple monkey dishwasher lamp";

    public const string Domain = "identity-test.test";

    public static string Email(string local) => $"{local}@{Domain}";

    public static string UniqueEmail(string prefix = "u") => Email($"{prefix}{Guid.NewGuid():N}"[..20]);

    /// <summary>48 byte ngẫu nhiên, base64 — cùng định dạng chủ dự án đặt trong .env.</summary>
    public static string NewSigningKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
}
