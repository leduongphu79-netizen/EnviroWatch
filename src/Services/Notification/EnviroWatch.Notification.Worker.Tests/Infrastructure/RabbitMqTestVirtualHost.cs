using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>
/// Virtual host RabbitMQ riêng (<c>envirowatch-test-&lt;guid&gt;</c>) cho test tiến trình thật (bài học N17): tiến trình không bao giờ thấy vhost <c>/</c> của
/// máy dev. Tạo và xóa qua Management API. Cần <c>rabbitmq</c> đang chạy.
/// </summary>
public sealed class RabbitMqTestVirtualHost : IAsyncDisposable
{
    public const string Host = "localhost";
    public const string User = "guest";
    public const string Pass = "guest";

    private readonly HttpClient _http = new() { BaseAddress = new Uri("http://localhost:15672/api/"), Timeout = TimeSpan.FromSeconds(15) };

    private RabbitMqTestVirtualHost()
    {
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{User}:{Pass}")));
    }

    public string Name { get; } = $"envirowatch-test-{Guid.NewGuid():N}";

    private string Encoded => Uri.EscapeDataString(Name);

    public static async Task<RabbitMqTestVirtualHost> CreateAsync()
    {
        var vhost = new RabbitMqTestVirtualHost();
        (await vhost._http.PutAsync($"vhosts/{vhost.Encoded}", Json("{}"))).EnsureSuccessStatusCode();
        (await vhost._http.PutAsync($"permissions/{vhost.Encoded}/{User}", Json("""{ "configure": ".*", "write": ".*", "read": ".*" }"""))).EnsureSuccessStatusCode();
        return vhost;
    }

    /// <summary>Queue có trong vhost này và có ít nhất <paramref name="consumers"/> consumer chưa.</summary>
    public async Task<bool> QueueHasConsumersAsync(string queue, int consumers = 1)
    {
        var response = await _http.GetAsync($"queues/{Encoded}/{Uri.EscapeDataString(queue)}");
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.TryGetProperty("consumers", out var c) && c.GetInt32() >= consumers;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            (await _http.DeleteAsync($"vhosts/{Encoded}")).EnsureSuccessStatusCode();
        }
        finally
        {
            _http.Dispose();
        }
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
}
