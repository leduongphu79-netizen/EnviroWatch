using System.Net;
using System.Text.Json;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>HTTP thật qua <see cref="EnvironmentalApiFactory"/> (Program.cs đầy đủ, store in-memory, không DB/RabbitMQ).</summary>
public sealed class EndpointTests : IAsyncLifetime
{
    private readonly InMemoryReadingStore _store = new();
    private EnvironmentalApiFactory _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new EnvironmentalApiFactory(_store);
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Regions_returns_the_28_catalog_regions()
    {
        var json = await GetJsonAsync("/api/v1/regions");

        Assert.Equal(28, json.GetArrayLength());
        var first = json[0];
        Assert.Equal("hanoi", first.GetProperty("slug").GetString());
        Assert.Equal("b0000001-0000-4000-8000-000000000001", first.GetProperty("id").GetString());
        Assert.Equal(21.0285, first.GetProperty("lat").GetDouble());
    }

    [Fact]
    public async Task Metrics_returns_13_with_bands_colour_infinity_as_null_and_rainfall_note()
    {
        var json = await GetJsonAsync("/api/v1/metrics");
        var metrics = json.GetProperty("metrics");

        Assert.Equal(13, metrics.GetArrayLength());
        Assert.Equal(3, json.GetProperty("groups").GetArrayLength());

        var pm25 = metrics[1];
        Assert.Equal("pm25", pm25.GetProperty("metric").GetString());
        Assert.Equal("µg/m³", pm25.GetProperty("unit").GetString());
        Assert.False(pm25.GetProperty("illustrative").GetBoolean());
        var bands = pm25.GetProperty("bands");
        Assert.Equal(9.0, bands[0].GetProperty("upTo").GetDouble());
        Assert.Equal("#2e7d32", bands[0].GetProperty("color").GetString());
        Assert.Equal(JsonValueKind.Null, bands[bands.GetArrayLength() - 1].GetProperty("upTo").ValueKind);

        var rainfall = metrics.EnumerateArray().Single(m => m.GetProperty("metric").GetString() == "rainfall");
        Assert.True(rainfall.GetProperty("illustrative").GetBoolean());
        Assert.Contains("not total rainfall", rainfall.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Current_returns_13_entries_with_null_value_for_missing_metrics()
    {
        await _store.InsertAsync(TestData.Row("aqi", 162, TestData.Now));

        var json = await GetJsonAsync("/api/v1/regions/hanoi/current");
        var metrics = json.GetProperty("metrics");

        Assert.Equal("hanoi", json.GetProperty("region").GetProperty("slug").GetString());
        Assert.Equal(13, metrics.GetArrayLength());

        var aqi = metrics[0];
        Assert.Equal(162, aqi.GetProperty("value").GetDouble());
        Assert.Equal("162", aqi.GetProperty("display").GetString());
        Assert.Equal("open-meteo", aqi.GetProperty("source").GetString());
        Assert.False(aqi.GetProperty("stale").GetBoolean());
        Assert.Equal("Unhealthy", aqi.GetProperty("category").GetProperty("label").GetString());

        var noise = metrics[12];
        Assert.Equal("noise", noise.GetProperty("metric").GetString());
        Assert.Equal(JsonValueKind.Null, noise.GetProperty("value").ValueKind);
        Assert.Equal(JsonValueKind.Null, noise.GetProperty("category").ValueKind);
    }

    [Fact]
    public async Task Current_by_guid_equals_current_by_slug()
    {
        await _store.InsertAsync(TestData.Row("aqi", 80, TestData.Now));

        var bySlug = await GetStringAsync("/api/v1/regions/hanoi/current");
        var byGuid = await GetStringAsync("/api/v1/regions/b0000001-0000-4000-8000-000000000001/current");
        Assert.Equal(bySlug, byGuid);
    }

    [Fact]
    public async Task History_returns_bucketed_points()
    {
        var b0 = BucketPlanner.Floor(TestData.Now.AddHours(-1), TimeSpan.FromMinutes(15));
        await _store.InsertAsync(TestData.Row("pm25", 10, b0.AddMinutes(1)));
        await _store.InsertAsync(TestData.Row("pm25", 30, b0.AddMinutes(2)));

        var json = await GetJsonAsync("/api/v1/regions/hanoi/history?metric=pm25&hours=24");

        Assert.Equal("PT15M", json.GetProperty("bucket").GetString());
        Assert.Equal(24, json.GetProperty("hours").GetInt32());
        var point = Assert.Single(json.GetProperty("points").EnumerateArray());
        Assert.Equal(20, point.GetProperty("avg").GetDouble());
        Assert.Equal(2, point.GetProperty("count").GetInt32());
    }

    [Theory]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=abc", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=0", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=721", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=1.5", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=-1", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=10000", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=1&hours=2", "invalid-hours")]
    [InlineData("/api/v1/regions/hanoi/history?metric=xyz", "invalid-metric")]
    [InlineData("/api/v1/regions/hanoi/history?metric=PM25", "invalid-metric")]
    [InlineData("/api/v1/regions/hanoi/history", "invalid-metric")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&metric=aqi", "invalid-metric")]
    [InlineData("/api/v1/regions/HANOI/current", "invalid-region")]
    [InlineData("/api/v1/regions/b0000001-0000-4000-8000-00000000zz01/current", "invalid-region")]
    [InlineData("/api/v1/regions/b0000001-0000-4000-8000-00000000zz01/history?metric=pm25", "invalid-region")]
    public async Task Bad_input_is_400_problem_json(string url, string code)
    {
        await AssertProblemAsync(url, HttpStatusCode.BadRequest, code);
    }

    [Theory]
    [InlineData("/api/v1/regions/atlantis/current")]
    [InlineData("/api/v1/regions/atlantis/history?metric=pm25")]
    [InlineData("/api/v1/regions/b0000001-0000-4000-8000-000000000099/current")]
    public async Task Unknown_region_is_404_problem_json(string url)
    {
        await AssertProblemAsync(url, HttpStatusCode.NotFound, "region-not-found");
    }

    [Fact]
    public async Task Error_details_never_name_an_internal_path()
    {
        // Service nằm sau Gateway: một đường dẫn /api/v1/... trong detail sẽ sai với client gọi qua /api/environmental/...
        foreach (var url in new[]
                 {
                     "/api/v1/regions/atlantis/current", "/api/v1/regions/HANOI/current",
                     "/api/v1/regions/hanoi/history?metric=xyz", "/api/v1/regions/hanoi/history?metric=aqi&hours=0",
                 })
        {
            using var doc = JsonDocument.Parse(await (await _client.GetAsync(url)).Content.ReadAsStringAsync());
            var detail = doc.RootElement.GetProperty("detail").GetString()!;
            Assert.DoesNotContain("/api", detail);
            Assert.DoesNotContain("/v1", detail);
        }

        using var notFound = JsonDocument.Parse(await (await _client.GetAsync("/api/v1/regions/atlantis/current")).Content.ReadAsStringAsync());
        Assert.Equal(
            "No monitored region matches this identifier. Use the regions endpoint to list valid identifiers.",
            notFound.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Error_body_never_reflects_client_input()
    {
        const string probe = "zz<script>alert(1)</script>";
        var response = await _client.GetAsync("/api/v1/regions/hanoi/history?metric=" + Uri.EscapeDataString(probe) + "&hours=24");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("script", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("zz", body);
    }

    [Fact]
    public async Task Map_has_28_entries_with_null_active_alerts_and_simulated_wind()
    {
        await _store.InsertAsync(TestData.Row("aqi", 162, TestData.Now));

        var json = await GetJsonAsync("/api/v1/map");

        Assert.Equal(28, json.GetArrayLength());
        foreach (var e in json.EnumerateArray())
        {
            // null chứ KHÔNG phải 0 (design §13, câu 1); trường vẫn phải có mặt.
            Assert.Equal(JsonValueKind.Null, e.GetProperty("activeAlerts").ValueKind);
            Assert.True(e.GetProperty("windDirection").GetProperty("simulated").GetBoolean());
        }

        Assert.Equal(162, json[0].GetProperty("aqi").GetDouble());
        Assert.Equal("Unhealthy", json[0].GetProperty("category").GetProperty("label").GetString());
        Assert.Equal("No data", json[1].GetProperty("category").GetProperty("label").GetString());
        Assert.Equal(JsonValueKind.Null, json[1].GetProperty("category").GetProperty("level").ValueKind);
    }

    [Fact]
    public async Task Fires_are_flagged_simulated()
    {
        var json = await GetJsonAsync("/api/v1/fires");

        Assert.True(json.GetProperty("simulated").GetBoolean());
        Assert.Equal("simulated-firms", json.GetProperty("source").GetString());
        Assert.Equal("2026-11-07", json.GetProperty("generatedFor").GetString());
        Assert.Equal(77, json.GetProperty("hotspots").GetArrayLength());
    }

    [Fact]
    public async Task Health_still_works_outside_the_v1_group()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task AssertProblemAsync(string url, HttpStatusCode status, string code)
    {
        var response = await _client.GetAsync(url);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("https://envirowatch.local/problems/" + code, doc.RootElement.GetProperty("type").GetString());
        Assert.Equal((int)status, doc.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("traceId").GetString()));
    }

    private async Task<string> GetStringAsync(string url)
    {
        var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<JsonElement> GetJsonAsync(string url)
    {
        using var doc = JsonDocument.Parse(await GetStringAsync(url));
        return doc.RootElement.Clone();
    }
}
