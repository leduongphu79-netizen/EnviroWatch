namespace EnviroWatch.Notification.Worker.Hosting;

/// <summary>
/// Header của chính service (design §5.3): phần còn lại (<c>Referrer-Policy</c>, <c>X-Frame-Options</c>, CSP) do Gateway đặt. Đặt trước khi chạy tiếp, nên phản hồi 401 / 404 / 500
/// sinh ở lớp trong cũng có. Thông báo là dữ liệu cá nhân: không proxy hay trình duyệt nào được lưu.
/// </summary>
public sealed class ApiResponseHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public ApiResponseHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext ctx)
    {
        var headers = ctx.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        if (ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            headers.CacheControl = "no-store";
            headers.Pragma = "no-cache";
        }

        return _next(ctx);
    }
}
