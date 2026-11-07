using System.Text.Json;
using EnviroWatch.Environmental.Api.Data;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>Toàn pipeline HTTP + <see cref="PostgresReadingStore"/> trên database test riêng (không phải environmental_db).</summary>
[Collection("postgres")]
public sealed class PostgresEndpointTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;
    private EnvironmentalApiFactory _factory = null!;
    private HttpClient _client = null!;

    public PostgresEndpointTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    public async Task InitializeAsync()
    {
        await _db.ResetAsync();
        _factory = new EnvironmentalApiFactory(new PostgresReadingStore(_db.DataSource));
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Current_history_and_map_work_against_postgres()
    {
        var store = _factory.Store;
        await store.InsertAsync(TestData.Row("aqi", 40, TestData.Now));
        await store.InsertAsync(TestData.Row("aqi", 162, TestData.Now.AddMinutes(-15))); // tới trễ, cũ hơn
        await store.InsertAsync(TestData.Row("humidity", 92, TestData.Now));

        using var current = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/regions/hanoi/current"));
        var metrics = current.RootElement.GetProperty("metrics");
        Assert.Equal(13, metrics.GetArrayLength());
        Assert.Equal(40, metrics[0].GetProperty("value").GetDouble());
        Assert.Equal("Good", metrics[0].GetProperty("category").GetProperty("label").GetString());

        using var history = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/regions/hanoi/history?metric=aqi&hours=1"));
        Assert.Equal(2, history.RootElement.GetProperty("points").EnumerateArray().Sum(p => p.GetProperty("count").GetInt32()));

        using var map = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/map"));
        Assert.Equal(40, map.RootElement[0].GetProperty("aqi").GetDouble());
        Assert.Equal(JsonValueKind.Null, map.RootElement[0].GetProperty("activeAlerts").ValueKind);
    }
}
