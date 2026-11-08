using EnviroWatch.Notification.Worker.Domain.Inbox;

namespace EnviroWatch.Notification.Worker.Hosting;

/// <summary>
/// Lỗi dạng <c>application/problem+json</c>. <c>detail</c> CHỈ là câu viết sẵn — không bao giờ phản chiếu chuỗi client gửi lên và không có chi tiết nội bộ.
/// </summary>
public static class ProblemResults
{
    private const string TypeBase = "https://envirowatch.local/problems/";

    public static IResult Unauthorized(HttpContext ctx) => Problem(ctx, 401, "unauthorized", "Unauthorized", "A valid access token is required.");

    /// <summary>Cùng một phản hồi cho id không tồn tại, id của người khác và id sai định dạng: 403 sẽ xác nhận "id này có thật".</summary>
    public static IResult NotificationNotFound(HttpContext ctx) => Problem(ctx, 404, "notification-not-found", "Notification not found",
        "You have no notification with this identifier.");

    public static IResult InvalidLimit(HttpContext ctx) => Problem(ctx, 400, "invalid-limit", "Invalid limit",
        $"Query parameter 'limit' must be a whole number from 1 to {InboxService.MaxLimit}.");

    public static IResult InvalidCursor(HttpContext ctx) => Problem(ctx, 400, "invalid-cursor", "Invalid cursor",
        "Query parameter 'cursor' must be a value returned as 'nextCursor' by this endpoint.");

    public static IResult InvalidUnread(HttpContext ctx) => Problem(ctx, 400, "invalid-unread", "Invalid unread filter",
        "Query parameter 'unread' must be 'true' or 'false'.");

    public static IResult InvalidRequest(HttpContext ctx) => Problem(ctx, 400, "invalid-request", "Invalid request",
        "The request body must be a JSON object with a string property 'upTo'.");

    public static IResult PayloadTooLarge(HttpContext ctx) => Problem(ctx, 413, "payload-too-large", "Payload too large",
        "The request body is too large.");

    private static IResult Problem(HttpContext ctx, int status, string code, string title, string detail) =>
        Results.Problem(
            statusCode: status,
            type: TypeBase + code,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["traceId"] = ctx.TraceIdentifier });
}
