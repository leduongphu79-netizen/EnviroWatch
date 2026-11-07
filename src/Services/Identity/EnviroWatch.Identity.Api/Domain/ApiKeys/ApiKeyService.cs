using System.Security.Cryptography;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Domain.ApiKeys;

public sealed record CreatedApiKey(ApiKey Key, string FullKey);

/// <summary>
/// Tầng 2: cấp, liệt kê, thu hồi API key (design §2.2). Phase 1 KHÔNG có nơi nào dùng key để xác thực: <see cref="VerifyAsync"/> là
/// logic thuần dành cho endpoint introspect của Gateway ở Phase 3 (quyết định câu 2, phương án (i)), có test ngay từ bây giờ.
/// </summary>
/// <remarks>Log chỉ ghi <c>ewk_&lt;keyId&gt;</c> (công khai) và Guid — không bao giờ secret hay key đầy đủ.</remarks>
public sealed class ApiKeyService
{
    private readonly IApiKeyStore _keys;
    private readonly IUserStore _users;
    private readonly ISecretGenerator _secrets;
    private readonly int _maxActive;
    private readonly TimeProvider _time;
    private readonly ILogger<ApiKeyService> _log;

    public ApiKeyService(
        IApiKeyStore keys, IUserStore users, ISecretGenerator secrets, IOptions<IdentityServiceOptions> options, TimeProvider time, ILogger<ApiKeyService> log)
    {
        _keys = keys;
        _users = users;
        _secrets = secrets;
        _maxActive = options.Value.ApiKeys.MaxActivePerUser;
        _time = time;
        _log = log;
    }

    public async Task<Result<CreatedApiKey>> CreateAsync(Guid userId, string? name, CancellationToken ct)
    {
        if (!TextRules.TryNormalizeDisplayName(name, out var cleanName))
        {
            return IdentityError.InvalidApiKeyName;
        }

        var (fullKey, keyId, secret) = ApiKeyFormat.Create(_secrets);
        var key = new ApiKey(
            Guid.NewGuid(), userId, keyId, ApiKeyFormat.HashSecret(secret), cleanName, [ApiKey.ReadScope],
            _time.GetUtcNow(), LastUsedAt: null, RevokedAt: null);

        if (!await _keys.TryCreateAsync(key, _maxActive, ct))
        {
            _log.LogInformation("API key limit ({Max}) reached for user {UserId}", _maxActive, userId);
            return IdentityError.ApiKeyLimitReached;
        }

        _log.LogInformation("API key {KeyPrefix} ({ApiKeyId}) created for user {UserId}", ApiKeyFormat.DisplayPrefix(keyId), key.Id, userId);

        // Lần DUY NHẤT key đầy đủ tồn tại ngoài tay người dùng: chỉ trả về, không lưu, không log.
        return new CreatedApiKey(key, fullKey);
    }

    public Task<IReadOnlyList<ApiKey>> ListAsync(Guid userId, CancellationToken ct) => _keys.ListAsync(userId, ct);

    public async Task<IdentityError> RevokeAsync(Guid userId, Guid id, CancellationToken ct)
    {
        if (!await _keys.RevokeAsync(userId, id, _time.GetUtcNow(), ct))
        {
            return IdentityError.ApiKeyNotFound;
        }

        _log.LogInformation("API key {ApiKeyId} revoked by user {UserId}", id, userId);
        return IdentityError.None;
    }

    /// <summary>
    /// Key hợp lệ khi: đúng định dạng, có trong DB, chưa thu hồi, secret khớp (so sánh thời gian hằng), chủ key còn <c>active</c> và còn
    /// vai trò developer / admin — hạ vai trò hay vô hiệu hóa chủ key là mọi key của họ hết dùng, không cần thu hồi từng cái.
    /// </summary>
    public async Task<ApiKey?> VerifyAsync(string? presented, CancellationToken ct)
    {
        if (!ApiKeyFormat.TryParse(presented, out var keyId, out var secret))
        {
            return null;
        }

        var key = await _keys.FindByKeyIdAsync(keyId, ct);
        if (key is null || key.RevokedAt is not null)
        {
            return null;
        }

        if (!CryptographicOperations.FixedTimeEquals(key.SecretHash, ApiKeyFormat.HashSecret(secret)))
        {
            return null;
        }

        var owner = await _users.FindByIdAsync(key.UserId, ct);
        return owner is { IsActive: true, Role: Roles.Developer or Roles.Admin } ? key : null;
    }
}
