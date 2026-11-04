using System.Collections.Concurrent;
using System.Net;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Hosting;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>
/// Điều kiện A: token WAQI (đi trên query string) không được xuất hiện trong log hay message lỗi —
/// kể cả khi log level hạ xuống Trace. Dùng DI thật của service (<c>AddIngestionCore</c>), chỉ thay
/// primary handler bằng handler giả (không gọi mạng).
/// </summary>
public class TokenLeakTests
{
    // Token giả, chỉ dùng trong test.
    private const string FakeToken = "leak-canary-7f3e9c1d";

    private static ServiceProvider BuildLiveServices(CapturingLoggerProvider logs, HttpStatusCode waqiStatus, string waqiBody)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ingestion:Mode"] = "Live",
            ["Ingestion:Waqi:Token"] = FakeToken,
        }).Build();

        var services = new ServiceCollection();
        // Trace cho MỌI category: chứng minh không phụ thuộc override "System.Net.Http.HttpClient": "Warning".
        services.AddLogging(b => b.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.AddIngestionCore(config);

        services.AddHttpClient(OpenMeteoAdapter.HttpClientName).ConfigurePrimaryHttpMessageHandler(() =>
            new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{ "current": { "temperature_2m": 30 } }""")));
        services.AddHttpClient(WaqiAdapter.HttpClientName).ConfigurePrimaryHttpMessageHandler(() =>
            new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(waqiBody, waqiStatus)));

        return services.BuildServiceProvider();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{ "status": "ok", "data": { "aqi": 120, "city": { "name": "Test Station", "geo": [21.0285, 105.8542] }, "iaqi": { "w": { "v": 2 } } } }""")]
    [InlineData(HttpStatusCode.OK, """{ "status": "error", "data": "Invalid key" }""")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    public async Task Waqi_token_never_appears_in_logs_or_statuses(HttpStatusCode status, string body)
    {
        var logs = new CapturingLoggerProvider();
        await using var sp = BuildLiveServices(logs, status, body);

        var adapters = sp.GetRequiredService<AdapterSet>().Adapters.Select(a => a.Name).ToList();
        Assert.Equal([Sources.OpenMeteo, Sources.Waqi, Sources.SimulatedNoise], adapters);

        var result = await sp.GetRequiredService<RegionPoller>()
            .PollAsync(RegionCatalog.FindBySlug("hanoi")!, DateTimeOffset.UtcNow, CancellationToken.None);

        // Kiểm chứng bộ bắt log hoạt động: client open-meteo (còn logger mặc định) đã log URL của nó.
        Assert.Contains(logs.Lines, l => l.Contains("api.open-meteo.com", StringComparison.Ordinal));

        Assert.DoesNotContain(logs.Lines, l => l.Contains(FakeToken, StringComparison.Ordinal));
        Assert.DoesNotContain(result.Statuses, s => (s.Error ?? "").Contains(FakeToken, StringComparison.Ordinal));
        // client waqi không có logger nào → không có dòng log nào chứa host WAQI từ IHttpClientFactory
        Assert.DoesNotContain(logs.Lines, l => l.Contains("api.waqi.info", StringComparison.Ordinal));
    }

    public sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> Lines => _lines.ToList();

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _lines);

        public void Dispose()
        {
        }

        private sealed class Logger(string category, ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                // Ghi cả message đã format, state thô (structured) và exception.
                sink.Enqueue($"{logLevel} {category}: {formatter(state, exception)} | {state} | {exception}");
            }
        }
    }
}
