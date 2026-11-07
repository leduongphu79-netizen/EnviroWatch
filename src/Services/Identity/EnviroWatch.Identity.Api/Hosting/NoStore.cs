namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// Phản hồi mang bí mật (access / refresh token, API key) không được lưu đệm ở trình duyệt hay proxy — RFC 6749 §5.1.
/// <c>Pragma: no-cache</c> cho bộ đệm HTTP/1.0 cũ không hiểu <c>Cache-Control</c>.
/// </summary>
public static class NoStore
{
    public static void Apply(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
    }
}
