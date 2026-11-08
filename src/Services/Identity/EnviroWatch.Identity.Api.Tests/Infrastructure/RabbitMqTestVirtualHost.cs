using System.Net.Http.Headers;
using System.Text;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>
/// Virtual host RabbitMQ riêng (<c>envirowatch-test-&lt;guid&gt;</c>), tạo và xóa qua Management API. Mỗi ca một vhost, vì ca "chưa có
/// binding" chỉ đúng khi chưa ai từng tạo queue trong vhost đó. Cần <c>docker compose up -d rabbitmq</c>.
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
