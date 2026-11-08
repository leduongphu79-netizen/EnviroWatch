using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EnviroWatch.Gateway.Tests.Infrastructure;

/// <summary>
/// Identity GIẢ cho <c>POST /internal/api-keys/introspect</c>: đếm số lần được gọi, ghi header khóa nội bộ, trả kết quả theo bảng key. Các chế
/// độ hỏng (ném lỗi, chậm, 500, 401, thân rác) để kiểm fail-closed. Không chạm mạng.
/// </summary>
public sealed class IntrospectionStub : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, (string KeyId, Guid ApiKeyId, Guid UserId)> _active = new(StringComparer.Ordinal);
    private int _calls;

    public enum Failure
    {
        None,
        Throw,
        Slow,
        Status500,
        Status401,
        Garbage,
        WrongKeyId,

        /// <summary>Mã khác 200 nhưng thân ghi "active": true (ví dụ proxy lỗi trả trang cũ) — vẫn phải fail-closed.</summary>
        NonOkWithActiveBody,
    }

    public Failure Mode { get; set; }

    public TimeSpan Delay { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<(string Method, string Path, string? InternalKey, string Body)> Received { get; } = new();

    public static string NewKey()
    {
        const string base32 = "abcdefghijklmnopqrstuvwxyz234567";
        var id = new string(RandomNumberGenerator.GetItems<char>(base32, 12));
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"ewk_{id}_{secret}";
    }

    public static string KeyIdOf(string key) => key.Substring(4, 12);

    /// <summary>Đăng ký key là hợp lệ ở "Identity".</summary>
    public string Activate(string? key = null)
    {
        key ??= NewKey();
        _active[key] = (KeyIdOf(key), Guid.NewGuid(), Guid.NewGuid());
        return key;
    }

    public void Revoke(string key) => _active.TryRemove(key, out _);

    protected override void Dispose(bool disposing)
    {
        // HttpClientFactory hủy handler khi hết vòng đời; stub dùng chung suốt test nên bỏ qua.
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Received.Enqueue((request.Method.Method, request.RequestUri!.AbsolutePath,
            request.Headers.TryGetValues("X-Internal-Key", out var v) ? string.Join(",", v) : null, body));

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        switch (Mode)
        {
            case Failure.Throw:
                throw new HttpRequestException("Connection refused (identity-api:8080)");
            case Failure.Slow:
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                break;
            case Failure.Status500:
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            case Failure.Status401:
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            case Failure.Garbage:
                return Json("""{"active":"maybe""");
        }

        var key = JsonDocument.Parse(body).RootElement.GetProperty("key").GetString()!;
        if (!_active.TryGetValue(key, out var found))
        {
            return Json("""{"active":false}""");
        }

        var keyId = Mode == Failure.WrongKeyId ? "zzzzzzzzzzzz" : found.KeyId;
        var ok = Json(JsonSerializer.Serialize(new { active = true, apiKeyId = found.ApiKeyId, keyId, userId = found.UserId, scopes = new[] { "read" } }));
        if (Mode == Failure.NonOkWithActiveBody)
        {
            ok.StatusCode = HttpStatusCode.ServiceUnavailable;
        }

        return ok;
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
