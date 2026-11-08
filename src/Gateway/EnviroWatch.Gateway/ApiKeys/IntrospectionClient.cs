using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.ApiKeys;

/// <summary>
/// Gọi <c>POST /internal/api-keys/introspect</c> của Identity (design §8.2). Key đi trong THÂN, khóa nội bộ trong header <c>X-Internal-Key</c>;
/// HttpClient đăng ký với <c>RemoveAllLoggers()</c> nên không có dòng log nào của thư viện về request này. Mọi bất thường (lỗi mạng, quá
/// <c>Timeout</c>, mã khác 200, thân lạ, <c>keyId</c> không khớp) → <see cref="IntrospectionResult.Unavailable"/>: fail-closed, không bao giờ
/// đoán là hợp lệ (design §9).
/// </summary>
public sealed class IntrospectionClient
{
    public const string HttpClientName = "identity-introspection";
    public const string Path = "internal/api-keys/introspect";
    public const string KeyHeader = "X-Internal-Key";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _clients;
    private readonly IntrospectionSettings _settings;
    private readonly ILogger<IntrospectionClient> _log;

    public IntrospectionClient(IHttpClientFactory clients, IOptions<GatewayOptions> options, ILogger<IntrospectionClient> log)
    {
        _clients = clients;
        _settings = options.Value.Introspection;
        _log = log;
    }

    public async Task<IntrospectionResult> IntrospectAsync(string apiKey, string expectedKeyId)
    {
        // Không gắn với RequestAborted của request "chủ": các request khác đang chờ cùng kết quả này (single-flight).
        using var timeout = new CancellationTokenSource(_settings.Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = JsonContent.Create(new { key = apiKey }) };
            request.Headers.TryAddWithoutValidation(KeyHeader, _settings.InternalKey.Trim());
            using var response = await _clients.CreateClient(HttpClientName).SendAsync(request, timeout.Token);
            if (response.StatusCode != System.Net.HttpStatusCode.OK)
            {
                _log.LogWarning("Identity introspection answered {StatusCode}; API key requests fail closed", (int)response.StatusCode);
                return IntrospectionResult.Unavailable;
            }

            var body = await response.Content.ReadFromJsonAsync<Body>(Json, timeout.Token);
            if (body is { Active: false })
            {
                return IntrospectionResult.Inactive;
            }

            if (body is { Active: true, KeyId: { } keyId, ApiKeyId: { } apiKeyId, UserId: { } userId } && keyId == expectedKeyId)
            {
                return new IntrospectionResult(IntrospectionOutcome.Active, keyId, apiKeyId, userId);
            }

            _log.LogWarning("Identity introspection returned an unexpected body; API key requests fail closed");
            return IntrospectionResult.Unavailable;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
        {
            // Chỉ tên kiểu exception: message có thể chứa địa chỉ nội bộ, và không bao giờ cần key.
            _log.LogWarning("Identity introspection failed ({Error}); API key requests fail closed", e.GetType().Name);
            return IntrospectionResult.Unavailable;
        }
    }

    private sealed record Body(bool? Active, string? KeyId, Guid? ApiKeyId, Guid? UserId);
}
