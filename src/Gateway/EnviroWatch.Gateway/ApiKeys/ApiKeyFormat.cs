namespace EnviroWatch.Gateway.ApiKeys;

/// <summary>
/// BẢN SAO kiểm định dạng API key của Identity (<c>EnviroWatch.Identity.Api.Domain.ApiKeys.ApiKeyFormat.TryParse</c>):
/// <c>ewk_&lt;12 base32 chữ thường&gt;_&lt;43 base64url&gt;</c>. Sai định dạng bị loại NGAY ở Gateway, không gọi Identity (design §8.1, lớp 3 của
/// §8.5). <c>GatewayIdentityCrossCheckTests</c> ĐỎ nếu hai bản cho kết quả khác nhau.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "ewk_";
    public const int KeyIdLength = 12;
    private const int EncodedSecretLength = 43;
    private const string KeyIdAlphabet = "abcdefghijklmnopqrstuvwxyz234567";

    public static int Length => Prefix.Length + KeyIdLength + 1 + EncodedSecretLength;

    /// <summary>Chỉ trả <c>keyId</c> (phần công khai); secret không rời hàm này.</summary>
    public static bool TryParse(string? key, out string keyId)
    {
        keyId = string.Empty;
        if (key is null || key.Length != Length || !key.StartsWith(Prefix, StringComparison.Ordinal) || key[Prefix.Length + KeyIdLength] != '_')
        {
            return false;
        }

        var id = key.AsSpan(Prefix.Length, KeyIdLength);
        foreach (var c in id)
        {
            if (!KeyIdAlphabet.Contains(c))
            {
                return false;
            }
        }

        foreach (var c in key.AsSpan(Prefix.Length + KeyIdLength + 1))
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
            {
                return false;
            }
        }

        keyId = id.ToString();
        return true;
    }

    public static string DisplayPrefix(string keyId) => Prefix + keyId;
}
