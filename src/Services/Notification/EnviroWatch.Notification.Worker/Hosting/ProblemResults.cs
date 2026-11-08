namespace EnviroWatch.Notification.Worker.Hosting;

/// <summary>
/// Lỗi dạng <c>application/problem+json</c>. <c>detail</c> CHỈ là câu viết sẵn — không bao giờ phản chiếu chuỗi client gửi lên và không có chi tiết nội bộ.
/// </summary>
public static class ProblemResults
{
    private const string TypeBase = "https://envirowatch.local/problems/";

    public static IResult Unauthorized(HttpContext ctx) => Problem(ctx, 401, "unauthorized", "Unauthorized", "A valid access token is required.");

    private static IResult Problem(HttpContext ctx, int status, string code, string title, string detail) =>
        Results.Problem(
            statusCode: status,
            type: TypeBase + code,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["traceId"] = ctx.TraceIdentifier });
}
