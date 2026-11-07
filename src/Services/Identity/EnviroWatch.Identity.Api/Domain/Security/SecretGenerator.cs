using System.Buffers.Text;
using System.Security.Cryptography;

namespace EnviroWatch.Identity.Api.Domain.Security;

/// <summary>Bí mật ngẫu nhiên an toàn mật mã, mã hóa base64url (không đệm). Interface để test cố định được giá trị khi cần.</summary>
public interface ISecretGenerator
{
    string NewSecret(int byteCount);
}

public sealed class RandomSecretGenerator : ISecretGenerator
{
    public string NewSecret(int byteCount) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(byteCount));
}
