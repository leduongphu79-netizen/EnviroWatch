using System.Security.Cryptography;
using EnviroWatch.Identity.Api.Domain.Security;
using Microsoft.Extensions.Options;
using BC = BCrypt.Net.BCrypt;

namespace EnviroWatch.Identity.Api.Hosting.Security;

/// <summary>
/// BCrypt trên digest SHA-384 (<c>EnhancedHashPassword</c> / <c>EnhancedVerify</c> của BCrypt.Net-Next 4.0.3, quyết định câu 6):
/// thư viện băm mật khẩu bằng SHA-384 rồi base64 (64 ký tự, không byte 0) trước khi đưa vào BCrypt, nên giới hạn 72 byte của
/// BCrypt không cắt mất phần nào của mật khẩu. Hành vi này được KIỂM CHỨNG bằng test (<c>PasswordHasherTests</c>), không chỉ tin
/// tài liệu.
/// </summary>
/// <remarks>
/// Chuỗi hash trông giống BCrypt thuần (<c>$2a$12$...</c>) nhưng chỉ <c>EnhancedVerify</c> kiểm được — mọi hash trong
/// <c>identity_db</c> đều là bản Enhanced (design §16).
/// </remarks>
public sealed class BCryptPasswordHasher : IPasswordHasher
{
    private readonly int _workFactor;

    // Hash giả cho nhánh "không có user": cùng work factor, sinh từ 32 byte ngẫu nhiên lúc chạy (không phải mật khẩu viết trong
    // code). Lazy để không làm chậm khởi động; sinh một lần cho cả tiến trình.
    private readonly Lazy<string> _dummyHash;

    public BCryptPasswordHasher(IOptions<IdentityServiceOptions> options)
    {
        _workFactor = options.Value.Password.WorkFactor;
        _dummyHash = new Lazy<string>(
            () => BC.EnhancedHashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), _workFactor),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public int WorkFactor => _workFactor;

    public string Hash(string password) => BC.EnhancedHashPassword(password, _workFactor);

    public bool Verify(string password, string? hash)
    {
        try
        {
            var matched = BC.EnhancedVerify(password, hash ?? _dummyHash.Value);
            return hash is not null && matched;
        }
        catch (Exception ex) when (ex is BCrypt.Net.SaltParseException or BCrypt.Net.HashInformationException or ArgumentException)
        {
            // Hash hỏng trong DB: coi như sai mật khẩu, không để lộ 500.
            return false;
        }
    }

    public bool NeedsRehash(string hash)
    {
        try
        {
            return BC.PasswordNeedsRehash(hash, _workFactor);
        }
        catch (Exception ex) when (ex is BCrypt.Net.HashInformationException or ArgumentException)
        {
            return false;
        }
    }
}
