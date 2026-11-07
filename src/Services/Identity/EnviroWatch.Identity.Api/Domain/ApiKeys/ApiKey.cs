namespace EnviroWatch.Identity.Api.Domain.ApiKeys;

/// <summary>Một dòng <c>api_keys</c>. Không bao giờ chứa secret: chỉ <see cref="SecretHash"/>. Không serialize trực tiếp ra phản hồi.</summary>
public sealed record ApiKey(
    Guid Id,
    Guid UserId,
    string KeyId,
    byte[] SecretHash,
    string Name,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt)
{
    /// <summary>Phase 1 chỉ có quyền đọc (các GET của Environmental).</summary>
    public const string ReadScope = "read";

    public bool IsActive => RevokedAt is null;
}

public interface IApiKeyStore
{
    /// <summary>
    /// <c>false</c> = người này đã có <paramref name="maxActive"/> key còn hiệu lực. Đếm và chèn trong cùng transaction có khóa dòng
    /// user (như giới hạn subscription), nên yêu cầu song song không vượt được.
    /// </summary>
    Task<bool> TryCreateAsync(ApiKey key, int maxActive, CancellationToken ct);

    /// <summary>Chỉ key của <paramref name="userId"/>.</summary>
    Task<IReadOnlyList<ApiKey>> ListAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// <c>true</c> nếu key <paramref name="id"/> THUỘC <paramref name="userId"/> (thu hồi ngay, hoặc đã thu hồi trước đó). Key của người
    /// khác và key không tồn tại đều <c>false</c>: cùng một câu SQL có <c>AND user_id = @user</c>, không thể lệch nhau (design §7.5).
    /// </summary>
    Task<bool> RevokeAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct);

    Task<ApiKey?> FindByKeyIdAsync(string keyId, CancellationToken ct);
}
