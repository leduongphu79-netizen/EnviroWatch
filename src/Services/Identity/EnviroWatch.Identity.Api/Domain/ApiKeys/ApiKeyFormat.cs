using System.Security.Cryptography;
using System.Text;
using EnviroWatch.Identity.Api.Domain.Security;

namespace EnviroWatch.Identity.Api.Domain.ApiKeys;

/// <summary>
/// API key dạng <c>ewk_&lt;keyId&gt;_&lt;secret&gt;</c> (design §2.2):
/// <list type="bullet">
///   <item><c>keyId</c>: 12 ký tự base32 chữ thường ngẫu nhiên (60 bit). Công khai: dùng để tra cứu và để người dùng nhận ra key
///   (<c>ewk_&lt;keyId&gt;</c> hiển thị trong danh sách).</item>
///   <item><c>secret</c>: 32 byte ngẫu nhiên, base64url (43 ký tự). DB chỉ lưu <see cref="HashSecret"/>.</item>
/// </list>
/// Tiền tố <c>ewk_</c> để công cụ quét bí mật nhận ra key bị lộ. SHA-256 là đủ (không BCrypt): secret có 256 bit entropy, còn BCrypt
/// làm mỗi request của Gateway (Phase 3) tốn ~250 ms CPU.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "ewk_";
    public const int KeyIdLength = 12;
    private const int SecretBytes = 32;
    private const int EncodedSecretLength = 43;
    private const string KeyIdAlphabet = "abcdefghijklmnopqrstuvwxyz234567";

    public static int Length => Prefix.Length + KeyIdLength + 1 + EncodedSecretLength;

    public static (string FullKey, string KeyId, string Secret) Create(ISecretGenerator secrets)
    {
        var keyId = new string(RandomNumberGenerator.GetItems<char>(KeyIdAlphabet, KeyIdLength));
        var secret = secrets.NewSecret(SecretBytes);
        return ($"{Prefix}{keyId}_{secret}", keyId, secret);
    }

    /// <summary>Lọc rác trước khi chạm DB. Vị trí cố định nên dấu <c>_</c> trong phần secret base64url không gây nhầm.</summary>
    public static bool TryParse(string? key, out string keyId, out string secret)
    {
        keyId = secret = string.Empty;
        if (key is null || key.Length != Length || !key.StartsWith(Prefix, StringComparison.Ordinal) || key[Prefix.Length + KeyIdLength] != '_')
        {
            return false;
        }

        var id = key.AsSpan(Prefix.Length, KeyIdLength);
        var sec = key.AsSpan(Prefix.Length + KeyIdLength + 1);
        foreach (var c in id)
        {
            if (!KeyIdAlphabet.Contains(c))
            {
                return false;
            }
        }

        foreach (var c in sec)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
            {
                return false;
            }
        }

        keyId = id.ToString();
        secret = sec.ToString();
        return true;
    }

    public static byte[] HashSecret(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    public static string DisplayPrefix(string keyId) => Prefix + keyId;
}
