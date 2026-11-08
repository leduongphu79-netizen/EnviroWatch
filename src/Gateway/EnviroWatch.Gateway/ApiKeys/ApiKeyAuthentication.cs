using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.ApiKeys;

/// <summary>
/// Thứ tự chống khuếch đại (design §8.5): [L1 flood, route không nhận key, sai định dạng — đã chặn trước khi tới đây] → cache (gồm cả
/// request đang chờ cùng key) → <b>L2 theo IP, chỉ khi cache trượt</b> → giới hạn đồng thời toàn cục → Identity. Một luồng key rác mỗi cái một
/// khác chỉ tạo tối đa <c>Introspect</c> lời gọi Identity mỗi cửa sổ cho mỗi IP.
/// </summary>
public sealed class ApiKeyAuthenticator : IDisposable
{
    private readonly IntrospectionCache _cache;
    private readonly IntrospectionClient _client;
    private readonly PartitionedRateLimiter<string> _perClient;
    private readonly ConcurrencyLimiter _concurrency;

    public ApiKeyAuthenticator(IntrospectionCache cache, IntrospectionClient client, IOptions<GatewayOptions> options)
    {
        _cache = cache;
        _client = client;
        var s = options.Value;
        _perClient = PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetSlidingWindowLimiter(key, _ => RateLimitSetup.Sliding(s.RateLimiting, s.RateLimiting.Introspect)));
        _concurrency = new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = s.Introspection.MaxConcurrent,
            QueueLimit = s.Introspection.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        });
    }

    public async Task<IntrospectionResult> AuthenticateAsync(string apiKey, string keyId, string clientKey, CancellationToken ct)
    {
        var cacheKey = IntrospectionCache.CacheKey(apiKey);
        var (entry, owner) = _cache.Join(cacheKey);
        if (!owner)
        {
            return await entry.Task.WaitAsync(ct);
        }

        IntrospectionResult result;
        try
        {
            result = await FetchAsync(apiKey, keyId, clientKey);
        }
        catch
        {
            result = IntrospectionResult.Unavailable;
        }

        _cache.Complete(cacheKey, entry, result);
        return result;
    }

    private async Task<IntrospectionResult> FetchAsync(string apiKey, string keyId, string clientKey)
    {
        using var perClient = _perClient.AttemptAcquire(clientKey);
        if (!perClient.IsAcquired)
        {
            return IntrospectionResult.RateLimited;
        }

        using var slot = await _concurrency.AcquireAsync();
        if (!slot.IsAcquired)
        {
            return IntrospectionResult.Unavailable;
        }

        return await _client.IntrospectAsync(apiKey, keyId);
    }

    public void Dispose()
    {
        _perClient.Dispose();
        _concurrency.Dispose();
    }
}

/// <summary>
/// Scheme <c>ApiKey</c>. Chỉ chạy khi request có <c>X-Api-Key</c>, khớp route proxy NHẬN key và Tầng 2 bật — đường lạ / health / route Identity
/// không bao giờ gây introspect. Kết quả xấu chỉ ghi lại (<see cref="GatewayItems"/>); <see cref="AuthenticationResultGuardMiddleware"/> chọn
/// 401 / 429 / 503.
/// </summary>
public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "ApiKey";

    private readonly ApiKeyAuthenticator _authenticator;
    private readonly IOptions<GatewayOptions> _gateway;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ApiKeyAuthenticator authenticator,
        IOptions<GatewayOptions> gateway)
        : base(options, logger, encoder)
    {
        _authenticator = authenticator;
        _gateway = gateway;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var presented = Request.Headers[CredentialGuardMiddleware.ApiKeyHeader];
        if (presented.Count != 1 || RouteFacts.For(Context) is not { AcceptsApiKey: true } || !_gateway.Value.Introspection.Enabled)
        {
            return AuthenticateResult.NoResult();
        }

        var apiKey = presented[0]!;
        if (!ApiKeyFormat.TryParse(apiKey, out var keyId))
        {
            GatewayItems.SetApiKeyOutcome(Context, IntrospectionOutcome.Inactive);
            GatewayItems.SetReason(Context, "api-key-malformed");
            return AuthenticateResult.Fail("Malformed API key.");
        }

        var result = await _authenticator.AuthenticateAsync(apiKey, keyId, RateLimitSetup.ClientKey(Context), Context.RequestAborted);
        GatewayItems.SetApiKeyOutcome(Context, result.Outcome);
        if (result.Outcome != IntrospectionOutcome.Active)
        {
            GatewayItems.SetReason(Context, result.Outcome switch
            {
                IntrospectionOutcome.RateLimited => "introspect-limit",
                IntrospectionOutcome.Unavailable => "introspect-unavailable",
                _ => "api-key-inactive",
            });
            return AuthenticateResult.Fail("API key not accepted.");
        }

        // Danh tính chỉ mang phần CÔNG KHAI (keyId, Guid); dùng cho phân vùng hạn mức developer và log truy cập.
        GatewayItems.SetPrincipal(Context, "apikey:" + ApiKeyFormat.DisplayPrefix(result.KeyId!));
        var identity = new ClaimsIdentity(
            [new Claim("api_key_id", result.ApiKeyId!.Value.ToString()), new Claim("key_id", result.KeyId!), new Claim("owner", result.UserId!.Value.ToString())],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
