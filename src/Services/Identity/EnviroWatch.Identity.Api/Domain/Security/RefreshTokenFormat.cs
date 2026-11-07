using System.Security.Cryptography;
using System.Text;

namespace EnviroWatch.Identity.Api.Domain.Security;

/// <summary>
/// Refresh token: <c>ewr_</c> + 32 byte ngẫu nhiên base64url (43 ký tự). DB chỉ lưu <see cref="Hash"/> (design §6.4).
/// SHA-256 là đủ (không cần BCrypt): token có 256 bit entropy nên không dò được bằng từ điển.
/// </summary>
public static class RefreshTokenFormat
{
    public const string Prefix = "ewr_";
    private const int SecretBytes = 32;
    private const int EncodedSecretLength = 43;

    public static string Create(ISecretGenerator secrets) => Prefix + secrets.NewSecret(SecretBytes);

    /// <summary>Lọc rác trước khi chạm DB: sai tiền tố / độ dài / bảng chữ thì coi như token không hợp lệ.</summary>
    public static bool IsWellFormed(string? token)
    {
        if (token is null || token.Length != Prefix.Length + EncodedSecretLength || !token.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var c in token.AsSpan(Prefix.Length))
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
            {
                return false;
            }
        }

        return true;
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
