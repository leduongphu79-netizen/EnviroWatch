namespace EnviroWatch.Identity.Api.Domain.Security;

/// <summary>Băm / kiểm mật khẩu. Cài đặt thật: <c>Hosting/Security/BCryptPasswordHasher</c> (BCrypt trên digest SHA-384).</summary>
public interface IPasswordHasher
{
    /// <summary><paramref name="password"/> phải đã qua <c>PasswordPolicy.TryPrepare</c> (NFC).</summary>
    string Hash(string password);

    /// <summary>
    /// <paramref name="hash"/> = <c>null</c> (không có user) → vẫn chạy một phép kiểm trên hash giả cùng work factor rồi trả
    /// <c>false</c>. Gộp vào cùng hàm để "không có user" và "sai mật khẩu" tốn đúng một phép băm (design §5.2).
    /// Hash hỏng → <c>false</c>, không ném.
    /// </summary>
    bool Verify(string password, string? hash);

    /// <summary>Hash có work factor thấp hơn cấu hình → nên băm lại sau khi đăng nhập thành công.</summary>
    bool NeedsRehash(string hash);
}
