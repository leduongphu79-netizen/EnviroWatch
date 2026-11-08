using System.Collections.Concurrent;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Serilog.Core;
using Serilog.Events;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// <c>UseSerilog</c> (Common) gán logger tĩnh <c>Log.Logger</c>: nhiều host test chạy SONG SONG thì log của host này có thể chảy vào sink của host khác. Test log chạy riêng, sau mọi test
/// song song (như Gateway).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialSerilogCollection
{
    public const string Name = "serial-serilog";
}

/// <summary>
/// Log không chứa token, khóa ký, cursor, thân request hay email (design §5.3). Đi qua pipeline Serilog THẬT với mức lọc THẬT của <c>appsettings.json</c>. Có ĐỐI CHỨNG: bật lại log mức Information
/// của <c>Microsoft.AspNetCore</c> thì chuỗi đánh dấu trong query PHẢI bị bắt — chứng minh phép đếm hoạt động và cấu hình mức log là thứ đang bảo vệ.
/// </summary>
[Collection(SerialSerilogCollection.Name)]
public sealed class InboxLeakTests : IAsyncLifetime
{
    private const string QueryMarker = "QUERYLEAKMARKER7731";
    private const string BodyMarker = "BODYLEAKMARKER4410";

    private readonly PostgresTestDatabase _db = new();
    private readonly string _key = TokenForge.NewSigningKey();

    public Task InitializeAsync() => _db.InitializeAsync();

    public Task DisposeAsync() => _db.DisposeAsync();

    private sealed class Sink : ILogEventSink
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> Lines => _lines.ToArray();

        public void Emit(LogEvent logEvent) => _lines.Enqueue($"{logEvent.Level} {logEvent.RenderMessage()} {logEvent.Exception} {string.Join(' ', logEvent.Properties.Select(p => $"{p.Key}={p.Value}"))}");
    }

    private async Task<(Sink Sink, string Good, string Forged)> RunEveryFlow(IReadOnlyDictionary<string, string?>? settings = null)
    {
        var sink = new Sink();
        using var factory = new NotificationApiFactory(_db.ConnectionString, _key, logs: sink, settings: settings);
        var client = factory.CreateClient();
        var user = Guid.NewGuid();
        await InboxData.InsertAsync(_db.DataSource, user, InboxData.Entry(DateTimeOffset.UtcNow.AddMinutes(-5)));
        var good = TokenForge.Sign(_key, TokenForge.Claims(user), DateTimeOffset.UtcNow);
        var forged = TokenForge.Sign(TokenForge.NewSigningKey(), TokenForge.Claims(user), DateTimeOffset.UtcNow);

        async Task Call(HttpMethod method, string path, string? token, string? json = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (token is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            }

            if (json is not null)
            {
                request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            }

            await client.SendAsync(request);
        }

        await Call(HttpMethod.Get, "/api/v1/notifications", good);
        await Call(HttpMethod.Get, "/api/v1/notifications/unread-count", good);
        await Call(HttpMethod.Get, $"/api/v1/notifications?cursor={QueryMarker}", good);
        await Call(HttpMethod.Get, $"/api/v1/notifications?limit={QueryMarker}", forged);
        await Call(HttpMethod.Get, "/api/v1/notifications", TokenForge.Unsigned(TokenForge.Claims()));
        await Call(HttpMethod.Post, "/api/v1/notifications/read-all", good, $$"""{"upTo":"{{BodyMarker}}","secret":"{{BodyMarker}}"}""");
        await Call(HttpMethod.Post, "/api/v1/notifications/read-all", good, BodyMarker);
        await Call(HttpMethod.Post, $"/api/v1/notifications/{Guid.NewGuid()}/read", good);
        await Call(HttpMethod.Get, "/nope", good);

        return (sink, good, forged);
    }

    [Fact]
    public async Task No_log_line_contains_a_token_the_signing_key_a_query_or_a_body()
    {
        var (sink, good, forged) = await RunEveryFlow();

        Assert.NotEmpty(sink.Lines);
        foreach (var secret in new[] { good, forged, _key, QueryMarker, BodyMarker })
        {
            Assert.DoesNotContain(sink.Lines, l => l.Contains(secret, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(sink.Lines, l => l.Contains("@test.invalid", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>ĐỐI CHỨNG: phép đếm thật sự nhìn thấy dòng rò nếu mức lọc bị nới.</summary>
    [Fact]
    public async Task Control_with_framework_logging_opened_up_the_query_marker_is_caught()
    {
        var (sink, _, _) = await RunEveryFlow(new Dictionary<string, string?>
        {
            ["Serilog:MinimumLevel:Override:Microsoft"] = "Information",
        });

        Assert.Contains(sink.Lines, l => l.Contains(QueryMarker, StringComparison.Ordinal));
    }
}
