using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.Simulation;
using Microsoft.Extensions.Primitives;

namespace EnviroWatch.Environmental.Api.Hosting;

/// <summary>Các endpoint đọc dưới <c>/api/v1</c>. Không biết gì về auth: auth gắn ở route group (design §7).</summary>
public static class EnvironmentalEndpoints
{
    private static readonly IReadOnlyList<RegionDto> Regions = RegionCatalog.All.Select(RegionDto.Create).ToArray();

    private static readonly MetricsResponse Metrics = new(
        MetricDefinitions.Groups,
        MetricDefinitions.Ordered.Select(MetricInfoDto.Create).ToArray());

    public static RouteGroupBuilder MapEnvironmentalEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/regions", () => Results.Ok(Regions));

        v1.MapGet("/metrics", () => Results.Ok(Metrics));

        v1.MapGet("/regions/{region}/current", async (string region, HttpContext ctx, ReadingQueryService queries) =>
        {
            var (status, found) = RegionResolver.Resolve(region);
            if (status != LookupStatus.Found)
            {
                return RegionProblem(status, ctx);
            }

            var snapshot = await queries.GetCurrentAsync(found!, ctx.RequestAborted);
            return Results.Ok(CurrentResponse.Create(snapshot));
        });

        v1.MapGet("/regions/{region}/history", async (string region, HttpContext ctx, ReadingQueryService queries) =>
        {
            var (status, found) = RegionResolver.Resolve(region);
            if (status != LookupStatus.Found)
            {
                return RegionProblem(status, ctx);
            }

            // Đọc thẳng query string thay vì bind int: lỗi bind của minimal API trả 400 với body mặc định, không
            // theo ProblemDetails của dự án; và ?hours=1&hours=2 phải bị coi là sai chứ không lặng lẽ lấy một giá trị.
            if (!TrySingle(ctx.Request.Query["metric"], out var metric))
            {
                return ProblemResults.InvalidMetric(ctx);
            }

            if (!TrySingle(ctx.Request.Query["hours"], out var hours))
            {
                return ProblemResults.InvalidHours(ctx);
            }

            var (request, error) = HistoryRequestParser.Parse(metric, hours);
            return error switch
            {
                HistoryRequestError.InvalidMetric => ProblemResults.InvalidMetric(ctx),
                HistoryRequestError.InvalidHours => ProblemResults.InvalidHours(ctx),
                _ => Results.Ok(HistoryResponse.Create(await queries.GetHistoryAsync(found!, request!, ctx.RequestAborted))),
            };
        });

        v1.MapGet("/map", async (HttpContext ctx, ReadingQueryService queries) =>
        {
            var entries = await queries.GetMapAsync(ctx.RequestAborted);
            return Results.Ok(entries.Select(MapEntryDto.Create).ToArray());
        });

        v1.MapGet("/fires", (TimeProvider time) => Results.Ok(FiresResponse.Create(FireHotspotSimulator.For(time.GetUtcNow()))));

        return v1;
    }

    private static IResult RegionProblem(LookupStatus status, HttpContext ctx) =>
        status == LookupStatus.NotFound ? ProblemResults.RegionNotFound(ctx) : ProblemResults.InvalidRegion(ctx);

    /// <summary>Không truyền → null (hợp lệ); truyền đúng một lần → giá trị đó; truyền nhiều lần → sai.</summary>
    private static bool TrySingle(StringValues values, out string? value)
    {
        value = values.Count == 1 ? values[0] : null;
        return values.Count <= 1;
    }
}
