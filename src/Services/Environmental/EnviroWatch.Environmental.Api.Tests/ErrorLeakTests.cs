using System.Net;
using System.Text.Json;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;
using Npgsql;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>Lỗi không lường trước (DB sập) → 500 chỉ có type/title/status/traceId, không lộ chi tiết nội bộ.</summary>
public sealed class ErrorLeakTests : IAsyncLifetime
{
    private const string Secret = "Host=postgres;Port=5432;Database=environmental_db;Username=postgres;Password=s3cr3t-pw";

    private EnvironmentalApiFactory _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new EnvironmentalApiFactory(new ThrowingStore());
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Theory]
    [InlineData("/api/v1/regions/hanoi/current")]
    [InlineData("/api/v1/regions/hanoi/history?metric=pm25&hours=24")]
    [InlineData("/api/v1/map")]
    public async Task Store_failure_returns_a_bare_500(string url)
    {
        var response = await _client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        using var doc = JsonDocument.Parse(body);
        Assert.Equal(
            ["status", "title", "traceId", "type"],
            doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));

        foreach (var leak in new[] { "Npgsql", "Host=", "Password", "s3cr3t", "readings", "PostgresReadingStore", " at ", "Exception" })
        {
            Assert.DoesNotContain(leak, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class ThrowingStore : IReadingStore
    {
        private static NpgsqlException Boom() =>
            new($"Failed to connect to {Secret}: relation \"readings\" does not exist");

        public Task<InsertResult> InsertAsync(Measurement measurement, CancellationToken ct = default) => throw Boom();

        public Task<IReadOnlyList<LatestReading>> GetLatestAsync(IReadOnlyList<Guid> regionIds, IReadOnlyList<string> metrics, CancellationToken ct = default) =>
            throw Boom();

        public Task<IReadOnlyList<HistoryBucket>> GetBucketsAsync(Guid regionId, string metric, DateTimeOffset from, DateTimeOffset to, TimeSpan width, CancellationToken ct = default) =>
            throw Boom();
    }
}
