using System.Globalization;
using System.Text.Json;

namespace EnviroWatch.Gateway.Hosting;

public enum GatewayProblem
{
    NotFound,
    Unauthorized,
    Forbidden,
    TooManyRequests,
    AmbiguousCredentials,
    InvalidCredentialHeaders,
    CredentialNotAccepted,
    InvalidApiKey,
    PayloadTooLarge,
    InvalidRequest,
    UpstreamUnavailable,
    UpstreamTimeout,
    ServiceUnavailable,
}

/// <summary>
/// Lỗi do CHÍNH Gateway sinh ra, dạng <c>application/problem+json</c> như Identity / Environmental. <c>detail</c> là câu viết sẵn: không phản
/// chiếu input, không nêu host / cổng / exception nội bộ, không nói lớp nào chặn (lý do thật chỉ ở log, xem <see cref="GatewayItems"/>).
/// </summary>
public static class GatewayProblems
{
    private const string TypeBase = "https://envirowatch.local/problems/";

    private static readonly Dictionary<GatewayProblem, (int Status, string Code, string Title, string Detail)> Map = new()
    {
        [GatewayProblem.NotFound] = (404, "not-found", "Not found", "No public endpoint matches this request."),
        [GatewayProblem.Unauthorized] = (401, "unauthorized", "Unauthorized", "The supplied credentials are missing, invalid or expired."),
        [GatewayProblem.Forbidden] = (403, "forbidden", "Forbidden", "Your role does not allow this operation."),
        [GatewayProblem.TooManyRequests] = (429, "too-many-requests", "Too many requests",
            "Too many requests. Wait for the number of seconds in the Retry-After header before trying again."),
        [GatewayProblem.AmbiguousCredentials] = (400, "ambiguous-credentials", "Ambiguous credentials",
            "Send either an Authorization bearer token or an X-Api-Key header, not both."),
        [GatewayProblem.InvalidCredentialHeaders] = (400, "invalid-credential-headers", "Invalid credential headers",
            "Send at most one X-Api-Key header."),
        [GatewayProblem.CredentialNotAccepted] = (401, "credential-not-accepted", "Credential not accepted",
            "API keys are only accepted on the environmental data endpoints. Use a bearer token here."),
        [GatewayProblem.InvalidApiKey] = (401, "invalid-api-key", "Invalid API key", "The API key is invalid or has been revoked."),
        [GatewayProblem.PayloadTooLarge] = (413, "payload-too-large", "Payload too large", "The request body is larger than this gateway accepts."),
        [GatewayProblem.InvalidRequest] = (400, "invalid-request", "Invalid request", "The request could not be read."),
        [GatewayProblem.UpstreamUnavailable] = (502, "upstream-unavailable", "Upstream unavailable",
            "The service behind this endpoint is not reachable. Try again later."),
        [GatewayProblem.UpstreamTimeout] = (504, "upstream-timeout", "Upstream timeout", "The service behind this endpoint did not respond in time."),
        [GatewayProblem.ServiceUnavailable] = (503, "service-unavailable", "Service unavailable", "This feature is temporarily unavailable."),
    };

    public static int StatusOf(GatewayProblem problem) => Map[problem].Status;

    public static async Task WriteAsync(HttpContext ctx, GatewayProblem problem, TimeSpan? retryAfter = null)
    {
        var (status, code, title, detail) = Map[problem];
        if (ctx.Response.HasStarted)
        {
            return;
        }

        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json";
        ctx.Response.Headers.CacheControl = "no-store";
        if (retryAfter is { } wait)
        {
            ctx.Response.Headers.RetryAfter = RetryAfterSeconds(wait).ToString(CultureInfo.InvariantCulture);
        }

        GatewayItems.SetProblem(ctx, code);
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            type = TypeBase + code,
            title,
            status,
            detail,
            traceId = ctx.TraceIdentifier,
        }));
    }

    /// <summary>Số giây nguyên dương, làm tròn LÊN: client đợi đúng số này thì chắc chắn qua.</summary>
    public static int RetryAfterSeconds(TimeSpan wait) => Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
}

/// <summary>Trạng thái nội bộ của một request (chỉ để log truy cập), lưu trong <c>HttpContext.Items</c>.</summary>
public static class GatewayItems
{
    private const string ReasonKey = "gw.reason";
    private const string ProblemKey = "gw.problem";
    private const string ClientKey = "gw.client";
    private const string PrincipalKey = "gw.principal";
    private const string ApiKeyOutcomeKey = "gw.apikey";

    public static void SetReason(HttpContext ctx, string reason) => ctx.Items[ReasonKey] = reason;

    public static string? Reason(HttpContext ctx) => ctx.Items[ReasonKey] as string;

    public static void SetProblem(HttpContext ctx, string code) => ctx.Items[ProblemKey] = code;

    public static string? Problem(HttpContext ctx) => ctx.Items[ProblemKey] as string;

    /// <summary>Khóa phân vùng IP đã chuẩn hóa (và đã qua trần, có thể là phân vùng tràn) — do L1 tính một lần cho mọi lớp sau.</summary>
    public static void SetClient(HttpContext ctx, string key) => ctx.Items[ClientKey] = key;

    public static string? Client(HttpContext ctx) => ctx.Items[ClientKey] as string;

    /// <summary>Danh tính đã kiểm cho log / phân vùng: <c>apikey:ewk_&lt;keyId&gt;</c> (Tầng 2). JWT đọc thẳng từ <c>HttpContext.User</c>.</summary>
    public static void SetPrincipal(HttpContext ctx, string principal) => ctx.Items[PrincipalKey] = principal;

    public static string? Principal(HttpContext ctx) => ctx.Items[PrincipalKey] as string;

    /// <summary>Kết quả kiểm API key (Tầng 2) để chọn 401 / 429 / 503.</summary>
    public static void SetApiKeyOutcome(HttpContext ctx, ApiKeys.IntrospectionOutcome outcome) => ctx.Items[ApiKeyOutcomeKey] = outcome;

    public static ApiKeys.IntrospectionOutcome? ApiKeyOutcome(HttpContext ctx) => ctx.Items[ApiKeyOutcomeKey] as ApiKeys.IntrospectionOutcome?;
}
