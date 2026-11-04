using System.Net;
using System.Text.Json;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>Port test WaqiAdapter của prototype.test.js + độ cũ của trạm + che token. Không gọi mạng thật.</summary>
public class WaqiAdapterTests
{
    // Token giả, chỉ dùng trong test.
    private const string FakeToken = "test-token-SECRET-4f9a";
    private static readonly Region Hanoi = RegionCatalog.FindBySlug("hanoi")!;
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(3);

    private static WaqiParseResultAccessor Parse(string json, DateTimeOffset? now = null)
    {
        using var doc = JsonDocument.Parse(json);
        return new WaqiParseResultAccessor(WaqiAdapter.Parse(doc.RootElement, now ?? Now, MaxAge));
    }

    public sealed record WaqiParseResultAccessor(WaqiAdapter.ParseResult Result)
    {
        public Dictionary<string, double> By => Result.Measurements.ToDictionary(m => m.Metric, m => m.Value);
    }

    [Fact]
    public void Parses_station_data_and_converts_wind_from_m_per_s_to_km_per_h()
    {
        var r = Parse("""{ "status": "ok", "data": { "aqi": 120, "idx": 1583, "city": { "name": "Hanoi US Embassy" }, "iaqi": { "t": { "v": 30 }, "h": { "v": 70 }, "w": { "v": 2 } } } }""");

        Assert.Equal(120, r.By["aqi"]);
        Assert.Equal(30, r.By["temperature"]);
        Assert.Equal(70, r.By["humidity"]);
        Assert.True(Math.Abs(r.By["wind"] - 7.2) < 1e-9, $"wind = {r.By["wind"]}");
        Assert.Equal(4, r.Result.Measurements.Count);
        Assert.All(r.Result.Measurements, m => Assert.Equal(Sources.Waqi, m.Source));
        Assert.Equal("Hanoi US Embassy", r.Result.StationName);
        Assert.Equal("1583", r.Result.StationIdx);
    }

    [Fact]
    public void Throws_with_api_message_on_error_status()
    {
        var ex = Assert.Throws<DataSourceException>(() => Parse("""{ "status": "error", "data": "Invalid key" }"""));
        Assert.Contains("Invalid key", ex.Message);
    }

    [Fact]
    public void Requires_a_token()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            new WaqiAdapter(new StubHttpClientFactory(new StubHttpMessageHandler(_ => throw new InvalidOperationException())),
                new WaqiOptions { Token = "  " }));
        Assert.Contains("token", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Aqi_dash_is_skipped_and_numeric_string_is_accepted()
    {
        Assert.False(Parse("""{ "status": "ok", "data": { "aqi": "-", "iaqi": { "t": { "v": 30 } } } }""").By.ContainsKey("aqi"));
        Assert.Equal(57, Parse("""{ "status": "ok", "data": { "aqi": "57" } }""").By["aqi"]);
    }

    [Fact]
    public void Stale_station_is_rejected_and_fresh_station_is_accepted()
    {
        // 4 giờ trước "Now" (05:00Z) = 01:00Z = 08:00+07:00
        var stale = """{ "status": "ok", "data": { "aqi": 99, "city": { "name": "Old Station" }, "time": { "iso": "2026-11-01T08:00:00+07:00" } } }""";
        var ex = Assert.Throws<DataSourceException>(() => Parse(stale));
        Assert.Contains("stale", ex.Message);
        Assert.Contains("Old Station", ex.Message);

        // 1 giờ trước = 04:00Z = 11:00+07:00
        var fresh = """{ "status": "ok", "data": { "aqi": 99, "time": { "iso": "2026-11-01T11:00:00+07:00" } } }""";
        var r = Parse(fresh);
        Assert.Equal(99, r.By["aqi"]);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero), r.Result.ObservedAt);
    }

    [Fact]
    public async Task Fetch_sends_token_in_query_but_never_in_error_messages()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Status(HttpStatusCode.Forbidden));
        var adapter = new WaqiAdapter(new StubHttpClientFactory(handler), new WaqiOptions { Token = FakeToken });

        var ex = await Assert.ThrowsAsync<DataSourceException>(() => adapter.FetchAsync(Hanoi, Now, CancellationToken.None));

        Assert.Contains("HTTP 403", ex.Message);
        Assert.DoesNotContain(FakeToken, ex.ToString());
        var url = Assert.Single(handler.Requests);
        Assert.Equal("api.waqi.info", url.Host);
        Assert.Contains("/feed/geo:21.0285;105.8542/", url.ToString());
        Assert.Contains("token=" + FakeToken, url.Query);
    }

    [Fact]
    public void Redact_masks_raw_and_url_encoded_token()
    {
        const string token = "a b/c";
        var text = $"x {token} y {Uri.EscapeDataString(token)} z";

        var redacted = WaqiAdapter.Redact(text, token);

        Assert.Equal("x *** y *** z", redacted);
    }
}
