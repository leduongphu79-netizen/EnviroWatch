using System.Diagnostics;
using System.Text.RegularExpressions;
using EnviroWatch.Gateway.RateLimiting;
using EnviroWatch.Gateway.Security;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.Hosting;

/// <summary>
/// <c>X-Request-Id</c> (design §6.2, quyết định câu 11): nhận giá trị client nếu khớp <c>[A-Za-z0-9._-]{1,64}</c> (chặn CR/LF và rác vào log),
/// ngược lại sinh mới. Chuyển sang service, trả trong phản hồi, làm <c>TraceIdentifier</c> (nên <c>traceId</c> của ProblemDetails = request id).
/// </summary>
public sealed partial class RequestIdMiddleware
{
    public const string Header = "X-Request-Id";

    private readonly RequestDelegate _next;

    public RequestIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public static bool IsAcceptable(string? value) => value is not null && AcceptablePattern().IsMatch(value);

    public Task InvokeAsync(HttpContext ctx)
    {
        var incoming = ctx.Request.Headers[Header];
        var id = incoming.Count == 1 && IsAcceptable(incoming[0]) ? incoming[0]! : Guid.NewGuid().ToString("N");
        ctx.Request.Headers[Header] = id;
        ctx.TraceIdentifier = id;
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers[Header] = id;
            return Task.CompletedTask;
        });
        return _next(ctx);
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex AcceptablePattern();
}

/// <summary>
/// Một dòng log truy cập mỗi request (design §6.4, câu 12). KHÔNG ghi: đường dẫn thô, query string, header xác thực, IP đầy đủ. Ghi: tên route
/// YARP, mã trạng thái, thời gian, danh tính đã kiểm (Guid / phần công khai của key), IP đã che, request id, lý do nội bộ khi bị chặn.
/// </summary>
public sealed class AccessLogMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AccessLogMiddleware> _log;

    public AccessLogMiddleware(RequestDelegate next, ILogger<AccessLogMiddleware> log)
    {
        _next = next;
        _log = log;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        var started = Stopwatch.GetTimestamp();
        using var scope = _log.BeginScope(new Dictionary<string, object> { ["RequestId"] = ctx.TraceIdentifier });
        try
        {
            await _next(ctx);
        }
        finally
        {
            _log.LogInformation(
                "{Method} {RouteId} -> {StatusCode} in {ElapsedMs:0} ms, {Principal}, client {ClientNet}, request {RequestId}{Reason}",
                SafeMethod(ctx.Request.Method), RouteName(ctx), ctx.Response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                Principal(ctx), ClientNetwork.Masked(ctx.Connection.RemoteIpAddress), ctx.TraceIdentifier,
                GatewayItems.Reason(ctx) is { } reason ? ", reason " + reason : string.Empty);
        }
    }

    /// <summary>Tên route YARP, hoặc tên endpoint của chính Gateway, hoặc <c>unmatched</c> — không bao giờ đường dẫn người dùng gửi.</summary>
    public static string RouteName(HttpContext ctx)
    {
        if (RouteFacts.For(ctx) is { } route)
        {
            return route.RouteId;
        }

        if (ctx.GetEndpoint() is not { } endpoint)
        {
            return "unmatched";
        }

        // So sánh với hằng (không ghi đường người dùng gửi): /health do Common map, không gắn được metadata.
        return endpoint.Metadata.GetMetadata<GatewayEndpointName>()?.Name ?? (ctx.Request.Path == "/health" ? "health" : "gateway");
    }

    private static string Principal(HttpContext ctx)
    {
        if (GatewayItems.Principal(ctx) is { } principal)
        {
            return principal;
        }

        if (ctx.User.Identity?.IsAuthenticated == true && Guid.TryParse(ctx.User.FindFirst(GatewayClaims.Subject)?.Value, out var id))
        {
            return "user:" + id;
        }

        return ctx.Request.Headers.Authorization.Count > 0 || ctx.Request.Headers.ContainsKey(CredentialGuardMiddleware.ApiKeyHeader)
            ? "unverified-credential"
            : "anonymous";
    }

    private static string SafeMethod(string method) => method.Length <= 10 && method.All(char.IsAsciiLetterUpper) ? method : "OTHER";
}

/// <summary>Tên endpoint cho log truy cập (<c>health</c>, <c>root</c>, <c>not-found</c>).</summary>
public sealed record GatewayEndpointName(string Name);

/// <summary>
/// Xóa header nội bộ / chuyển tiếp do CLIENT gửi, ngay ở cửa (design §6.1): không đoạn code nào của Gateway hay service phía sau được thấy danh
/// tính / IP giả. Chạy SAU ForwardedHeaders (nếu bật, nó đã dùng <c>X-Forwarded-For</c> của proxy tin cậy để đặt IP), nên xóa ở đây không làm mất
/// IP thật. YARP tự đặt lại <c>X-Forwarded-For/Proto/Host</c> từ IP mà Gateway đã xác định.
/// </summary>
public sealed class HeaderSanitizerMiddleware
{
    private static readonly string[] Prefixes = ["X-User-", "X-Internal-", "X-Gateway-", "X-Auth-", "X-Forwarded-", "X-Original-"];

    private static readonly string[] Exact = ["Forwarded", "X-Real-IP", "X-Client-IP", "Cookie"];

    private readonly RequestDelegate _next;

    public HeaderSanitizerMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public static bool IsStripped(string header) =>
        Exact.Any(h => string.Equals(h, header, StringComparison.OrdinalIgnoreCase))
        || Prefixes.Any(p => header.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public Task InvokeAsync(HttpContext ctx)
    {
        var headers = ctx.Request.Headers;
        foreach (var name in headers.Keys.Where(IsStripped).ToList())
        {
            headers.Remove(name);
        }

        return _next(ctx);
    }
}

/// <summary>
/// Header an toàn tối thiểu cho MỌI phản hồi; CSP <c>default-src 'none'</c> CHỈ cho route proxy API (quyết định bổ sung §14 — trang Swagger
/// Phase 3 sẽ cần ngoại lệ). HSTS không đặt: dev là HTTP thuần.
/// </summary>
public sealed class SecurityHeadersMiddleware
{
    public const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>
    /// <c>Vary: Origin</c> TƯỜNG MINH cho MỌI phản hồi (design §5): CORS chạy cho mọi request, nên phản hồi có hay không có
    /// <c>Access-Control-Allow-Origin</c> tùy theo Origin của request — kể cả khi chỉ có một origin cho phép (framework KHÔNG tự thêm trong
    /// trường hợp đó), khi origin không khớp, và khi không có Origin. Thiếu Vary, một cache dùng chung có thể trả phản hồi của origin này cho
    /// origin khác. Giữ các giá trị Vary sẵn có (ví dụ <c>Accept-Encoding</c> của service), không nhân đôi.
    /// </summary>
    public static void AddVaryOrigin(IHeaderDictionary headers)
    {
        var existing = headers.Vary.SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToList();
        if (existing.Contains("*") || existing.Contains("Origin", StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        existing.Add("Origin");
        headers.Vary = string.Join(", ", existing);
    }

    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext ctx)
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            h.XFrameOptions = "DENY";
            if (RouteFacts.For(ctx) is not null)
            {
                h.ContentSecurityPolicy = ContentSecurityPolicy;
            }

            AddVaryOrigin(h);

            // Lớp cuối: dù service hay transform nào lọt, phản hồi ra ngoài không mang tên / phiên bản máy chủ.
            h.Remove("Server");
            h.Remove("X-Powered-By");
            h.Remove("X-AspNet-Version");
            return Task.CompletedTask;
        });
        return _next(ctx);
    }
}

/// <summary>
/// Giới hạn thân request (design §7, câu 13). <c>Content-Length</c> vượt → 413 ngay, không chuyển tiếp. Thân chunked (không có Content-Length)
/// do giới hạn Kestrel (<c>MaxRequestBodySize</c>, đặt cùng giá trị trong Program.cs) chặn khi đọc.
/// </summary>
public sealed class BodySizeMiddleware
{
    private readonly RequestDelegate _next;

    public BodySizeMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext ctx, IOptions<GatewayOptions> options)
    {
        var max = options.Value.MaxRequestBodyBytes;
        if (ctx.Request.ContentLength > max)
        {
            GatewayItems.SetReason(ctx, "body-too-large");
            return GatewayProblems.WriteAsync(ctx, GatewayProblem.PayloadTooLarge);
        }

        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = max;
        }

        return _next(ctx);
    }
}
