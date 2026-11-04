using System.Net.Http.Headers;
using System.Text;

namespace EnviroWatch.Alert.Worker.Tests.Infrastructure;

/// <summary>
/// Virtual host RabbitMQ RIÊNG cho mỗi lần chạy test (<c>envirowatch-test-&lt;guid&gt;</c>), tạo và xóa qua
/// Management HTTP API (cổng 15672 của container <c>envirowatch-rabbitmq</c>).
/// </summary>
/// <remarks>
/// Lý do (QUY TẮC 4): exchange <c>MeasurementRecorded</c> / <c>AlertTriggered</c> trên vhost <c>/</c> là
/// exchange dùng chung với alert-worker đang chạy. Nếu test publish ở đó, container cũng nhận message
/// (ghi rác vào alert_db, phát thêm alert) và các assert "đúng một alert" đỏ. Exchange/queue trong vhost
/// riêng thì container không thấy. Xóa vhost là xóa sạch mọi exchange/queue test đã tạo.
/// </remarks>
public sealed class RabbitMqTestVirtualHost : IAsyncLifetime
{
    public const string Host = "localhost";
    public const string User = "guest";
    public const string Pass = "guest";
    private const string ManagementUrl = "http://localhost:15672/api/";

    private readonly HttpClient _http = new() { BaseAddress = new Uri(ManagementUrl), Timeout = TimeSpan.FromSeconds(15) };

    public string VirtualHost { get; } = $"envirowatch-test-{Guid.NewGuid():N}";

    private string EncodedVhost => Uri.EscapeDataString(VirtualHost);

    public async Task InitializeAsync()
    {
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes($"{User}:{Pass}")));

        (await _http.PutAsync($"vhosts/{EncodedVhost}", Json("{}"))).EnsureSuccessStatusCode();
        (await _http.PutAsync($"permissions/{EncodedVhost}/{User}",
            Json("""{ "configure": ".*", "write": ".*", "read": ".*" }"""))).EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        try
        {
            (await _http.DeleteAsync($"vhosts/{EncodedVhost}")).EnsureSuccessStatusCode();
        }
        finally
        {
            _http.Dispose();
        }
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
}

[CollectionDefinition("rabbitmq")]
public sealed class RabbitMqCollection : ICollectionFixture<RabbitMqTestVirtualHost>
{
}
