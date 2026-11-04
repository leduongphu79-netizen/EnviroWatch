using System.Net;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>Port các test OpenMeteoAdapter của prototype.test.js + kiểm tra current_units. Không gọi mạng thật.</summary>
public class OpenMeteoAdapterTests
{
    private static readonly Region Hanoi = RegionCatalog.FindBySlug("hanoi")!;
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    private const string AirBody =
        """{ "current": { "us_aqi": 88, "pm2_5": 28.1, "pm10": 40, "carbon_monoxide": 300, "nitrogen_dioxide": 20, "sulphur_dioxide": 5, "ozone": 60, "uv_index": 7.2 } }""";

    private const string WeatherBody =
        """{ "current": { "temperature_2m": 31.2, "relative_humidity_2m": 74, "precipitation": 0.4, "wind_speed_10m": 12.5 } }""";

    private static OpenMeteoAdapter Adapter(StubHttpMessageHandler handler) =>
        new(new StubHttpClientFactory(handler), new OpenMeteoOptions());

    private static bool IsAir(HttpRequestMessage r) => r.RequestUri!.Host.StartsWith("air-quality", StringComparison.Ordinal);

    [Fact]
    public async Task Maps_weather_and_air_quality_fields_to_12_metrics()
    {
        var handler = new StubHttpMessageHandler(r => StubHttpMessageHandler.Json(IsAir(r) ? AirBody : WeatherBody));

        var outList = await Adapter(handler).FetchAsync(Hanoi, Now, CancellationToken.None);
        var by = outList.ToDictionary(m => m.Metric, m => m.Value);

        Assert.Equal(12, outList.Count);
        Assert.Equal(88, by["aqi"]);
        Assert.Equal(28.1, by["pm25"]);
        Assert.Equal(7.2, by["uv"]);
        Assert.Equal(31.2, by["temperature"]);
        Assert.Equal(74, by["humidity"]);
        Assert.Equal(0.4, by["rainfall"]);
        Assert.Equal(12.5, by["wind"]);
        Assert.All(outList, m => Assert.Equal(Sources.OpenMeteo, m.Source));
        Assert.DoesNotContain(outList, m => m.Metric == "noise");
    }

    [Fact]
    public async Task Requests_km_per_hour_wind_and_uses_invariant_coordinates()
    {
        var handler = new StubHttpMessageHandler(r => StubHttpMessageHandler.Json(IsAir(r) ? AirBody : WeatherBody));

        await Adapter(handler).FetchAsync(RegionCatalog.FindBySlug("jakarta")!, Now, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        var weather = handler.Requests.Single(u => u.Host == "api.open-meteo.com").ToString();
        Assert.Contains("wind_speed_unit=kmh", weather);
        Assert.Contains("latitude=-6.2088&longitude=106.8456", weather); // dấu chấm, không phải dấu phẩy
        Assert.Contains("current=temperature_2m,relative_humidity_2m,precipitation,wind_speed_10m", weather);
    }

    [Fact]
    public async Task Survives_one_endpoint_failing()
    {
        var handler = new StubHttpMessageHandler(r => IsAir(r)
            ? StubHttpMessageHandler.Status(HttpStatusCode.InternalServerError)
            : StubHttpMessageHandler.Json("""{ "current": { "temperature_2m": 30 } }"""));

        var outList = await Adapter(handler).FetchAsync(Hanoi, Now, CancellationToken.None);

        Assert.Equal(["temperature"], outList.Select(m => m.Metric));
    }

    [Fact]
    public async Task Throws_when_both_endpoints_fail()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Status(HttpStatusCode.ServiceUnavailable));

        var ex = await Assert.ThrowsAsync<DataSourceException>(() => Adapter(handler).FetchAsync(Hanoi, Now, CancellationToken.None));

        Assert.Contains("weather: HTTP 503", ex.Message);
        Assert.Contains("air: HTTP 503", ex.Message);
    }

    [Fact]
    public async Task Skips_null_and_non_numeric_values()
    {
        var handler = new StubHttpMessageHandler(r => StubHttpMessageHandler.Json(IsAir(r)
            ? """{ "current": { "us_aqi": null, "pm2_5": "n/a", "pm10": 40 } }"""
            : """{ "current": { } }"""));

        var outList = await Adapter(handler).FetchAsync(Hanoi, Now, CancellationToken.None);

        Assert.Equal(["pm10"], outList.Select(m => m.Metric));
    }

    [Fact]
    public async Task Drops_metric_whose_current_units_differ_from_expected_without_converting()
    {
        // Ví dụ Open-Meteo đổi mặc định gió sang m/s: phải BỎ, không tự quy đổi.
        var handler = new StubHttpMessageHandler(r => StubHttpMessageHandler.Json(IsAir(r)
            ? """{ "current_units": { "pm2_5": "μg/m³", "us_aqi": "USAQI", "uv_index": "" }, "current": { "pm2_5": 28.1, "us_aqi": 88, "uv_index": 7.2 } }"""
            : """{ "current_units": { "temperature_2m": "°F", "wind_speed_10m": "m/s", "relative_humidity_2m": "%" }, "current": { "temperature_2m": 88, "wind_speed_10m": 3, "relative_humidity_2m": 74 } }"""));

        var outList = await Adapter(handler).FetchAsync(Hanoi, Now, CancellationToken.None);
        var metrics = outList.Select(m => m.Metric).ToList();

        Assert.DoesNotContain("temperature", metrics);
        Assert.DoesNotContain("wind", metrics);
        Assert.Contains("humidity", metrics);
        // μ (Hy Lạp, U+03BC) của Open-Meteo được chấp nhận như µ (U+00B5)
        Assert.Contains("pm25", metrics);
        Assert.Contains("aqi", metrics);
        Assert.Contains("uv", metrics);
    }
}
