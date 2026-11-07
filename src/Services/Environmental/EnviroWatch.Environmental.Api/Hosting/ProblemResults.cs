using EnviroWatch.Environmental.Api.Domain;

namespace EnviroWatch.Environmental.Api.Hosting;

/// <summary>
/// Lỗi 400/404 dạng <c>application/problem+json</c>. <c>detail</c> CHỈ là câu viết sẵn — không bao giờ phản chiếu
/// chuỗi client gửi lên, và không bao giờ chứa chi tiết nội bộ (design §4.7).
/// </summary>
public static class ProblemResults
{
    private const string TypeBase = "https://envirowatch.local/problems/";

    private static readonly string AllowedMetrics = string.Join(", ", MetricDefinitions.OrderedNames);

    public static IResult InvalidRegion(HttpContext ctx) => Problem(ctx, 400, "invalid-region", "Invalid region",
        "Region must be a lowercase slug (for example 'hanoi') or a GUID in the form xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx.");

    // Không nêu đường dẫn cụ thể: service nằm sau Gateway nên /api/v1/... nội bộ khác URL công khai /api/environmental/...
    public static IResult RegionNotFound(HttpContext ctx) => Problem(ctx, 404, "region-not-found", "Region not found",
        "No monitored region matches this identifier. Use the regions endpoint to list valid identifiers.");

    public static IResult InvalidMetric(HttpContext ctx) => Problem(ctx, 400, "invalid-metric", "Invalid metric",
        $"Query parameter 'metric' is required. Allowed metrics: {AllowedMetrics}.");

    public static IResult InvalidHours(HttpContext ctx) => Problem(ctx, 400, "invalid-hours", "Invalid hours",
        $"Query parameter 'hours' must be a whole number from {HistoryRequestParser.MinHours} to {HistoryRequestParser.MaxHours}.");

    private static IResult Problem(HttpContext ctx, int status, string code, string title, string detail) =>
        Results.Problem(
            statusCode: status,
            type: TypeBase + code,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["traceId"] = ctx.TraceIdentifier });
}
