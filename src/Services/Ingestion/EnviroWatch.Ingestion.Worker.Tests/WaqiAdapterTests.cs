using System.Net;
using System.Text.Json;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>
/// Port test WaqiAdapter của prototype.test.js + độ cũ của trạm + khoảng cách trạm + che token.
/// Không gọi mạng thật.
/// </summary>
public class WaqiAdapterTests
{
    // Token giả, chỉ dùng trong test.
    private const string FakeToken = "test-token-SECRET-4f9a";
    private static readonly Region Hanoi = RegionCatalog.FindBySlug("hanoi")!;
    private static readonly Region Hcmc = RegionCatalog.FindBySlug("hcmc")!;
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(3);
    private const double MaxDistanceKm = 50;

    /// <summary><c>city</c> có geo đúng tọa độ Hà Nội (khoảng cách 0 km).</summary>
    private const string HanoiCity = """ "city": { "name": "Hanoi US Embassy", "geo": [21.0285, 105.8542] } """;

    private static ParsedAccessor Parse(string json, Region? region = null, DateTimeOffset? now = null)
    {
        using var doc = JsonDocument.Parse(json);
        return new ParsedAccessor(WaqiAdapter.Parse(doc.RootElement, region ?? Hanoi, now ?? Now, MaxAge, MaxDistanceKm));
    }

    public sealed record ParsedAccessor(WaqiAdapter.ParseResult Result)
    {
        public Dictionary<string, double> By => Result.Measurements.ToDictionary(m => m.Metric, m => m.Value);
    }

    [Fact]
    public void Parses_station_data_and_converts_wind_from_m_per_s_to_km_per_h()
    {
        var r = Parse($$"""{ "status": "ok", "data": { "aqi": 120, "idx": 1583, {{HanoiCity}}, "iaqi": { "t": { "v": 30 }, "h": { "v": 70 }, "w": { "v": 2 } } } }""");

        Assert.Equal(120, r.By["aqi"]);
        Assert.Equal(30, r.By["temperature"]);
        Assert.Equal(70, r.By["humidity"]);
        Assert.Equal(7.2, r.By["wind"]);
        Assert.Equal(4, r.Result.Measurements.Count);
        Assert.All(r.Result.Measurements, m => Assert.Equal(Sources.Waqi, m.Source));
        Assert.Equal("Hanoi US Embassy", r.Result.StationName);
        Assert.Equal("1583", r.Result.StationIdx);
        Assert.Equal(0, r.Result.DistanceKm, precision: 6);
    }

    /// <summary>Giá trị thật từ smoke test Bangkok: 3.3 m/s × 3.6 = 11.879999999999999 trong double → làm tròn 2 số.</summary>
    [Fact]
    public void Converted_wind_is_rounded_to_metric_decimals_plus_one()
    {
        var r = Parse($$"""{ "status": "ok", "data": { {{HanoiCity}}, "iaqi": { "w": { "v": 3.3 } } } }""");

        Assert.Equal(11.88, r.By["wind"]);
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
        Assert.False(Parse($$"""{ "status": "ok", "data": { "aqi": "-", {{HanoiCity}}, "iaqi": { "t": { "v": 30 } } } }""").By.ContainsKey("aqi"));
        Assert.Equal(57, Parse($$"""{ "status": "ok", "data": { "aqi": "57", {{HanoiCity}} } }""").By["aqi"]);
    }

    [Fact]
    public void Stale_station_is_rejected_and_fresh_station_is_accepted()
    {
        // 4 giờ trước "Now" (05:00Z) = 01:00Z = 08:00+07:00
        var stale = """{ "status": "ok", "data": { "aqi": 99, "city": { "name": "Old Station", "geo": [21.0285, 105.8542] }, "time": { "iso": "2026-11-01T08:00:00+07:00" } } }""";
        var ex = Assert.Throws<DataSourceException>(() => Parse(stale));
        Assert.Contains("stale", ex.Message);
        Assert.Contains("Old Station", ex.Message);

        // 1 giờ trước = 04:00Z = 11:00+07:00
        var fresh = $$"""{ "status": "ok", "data": { "aqi": 99, {{HanoiCity}}, "time": { "iso": "2026-11-01T11:00:00+07:00" } } }""";
        var r = Parse(fresh);
        Assert.Equal(99, r.By["aqi"]);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero), r.Result.ObservedAt);
    }

    /// <summary>Ca thật từ smoke 3a: feed/geo cho HCMC trả trạm ở Ubon Ratchathani, Thái Lan.</summary>
    [Fact]
    public void Hcmc_rejects_the_ubon_ratchathani_station()
    {
        var json = """
            { "status": "ok", "data": { "aqi": 40, "idx": 12797,
              "city": { "name": "Nai Mueang,Mueang,Ubon Ratchathani , Thailand", "geo": [15.2448, 104.8473] } } }
            """;

        var ex = Assert.Throws<DataSourceException>(() => Parse(json, Hcmc));

        Assert.Contains("Ubon Ratchathani", ex.Message);
        Assert.Contains("km from hcmc", ex.Message);
        Assert.Contains("rejected", ex.Message);
        var km = GeoDistance.HaversineKm(Hcmc.Latitude, Hcmc.Longitude, 15.2448, 104.8473);
        Assert.InRange(km, 500, 600); // ~530 km
    }

    [Fact]
    public void A_station_10_km_away_is_accepted()
    {
        // 0.0899° vĩ độ ≈ 10 km về phía bắc của HCMC
        var json = """{ "status": "ok", "data": { "aqi": 77, "city": { "name": "Near Station", "geo": [10.9130, 106.6297] } } }""";

        var r = Parse(json, Hcmc);

        Assert.Equal(77, r.By["aqi"]);
        Assert.InRange(r.Result.DistanceKm, 9.5, 10.5);
    }

    [Theory]
    [InlineData("""{ "name": "No Geo Station" }""")]
    [InlineData("""{ "name": "No Geo Station", "geo": [] }""")]
    [InlineData("""{ "name": "No Geo Station", "geo": ["x", "y"] }""")]
    public void A_station_without_geo_is_rejected(string city)
    {
        var json = $$"""{ "status": "ok", "data": { "aqi": 77, "city": {{city}} } }""";

        var ex = Assert.Throws<DataSourceException>(() => Parse(json, Hcmc));

        Assert.Contains("No Geo Station", ex.Message);
        Assert.Contains("no city.geo", ex.Message);
    }

    [Fact]
    public void Haversine_matches_a_known_distance()
    {
        // Hà Nội ↔ TP.HCM ≈ 1.137 km đường chim bay
        var km = GeoDistance.HaversineKm(Hanoi.Latitude, Hanoi.Longitude, Hcmc.Latitude, Hcmc.Longitude);
        Assert.InRange(km, 1120, 1150);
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
