using EnviroWatch.Identity.Api.Domain.Accounts;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// User của request hiện tại, đã được nạp từ DB và kiểm (active, <c>tv</c> khớp) trong <c>OnTokenValidated</c>. Handler đọc user id
/// TỪ ĐÂY — không bao giờ từ URL hay thân request (chống IDOR, design §7.5).
/// </summary>
public static class CurrentUser
{
    private const string ItemKey = "envirowatch.identity.user";

    public static void Set(HttpContext ctx, UserAccount user) => ctx.Items[ItemKey] = user;

    /// <summary>Chỉ gọi trong endpoint có <c>RequireAuthorization</c>: tới được handler nghĩa là đã có user.</summary>
    public static UserAccount Get(HttpContext ctx) =>
        ctx.Items[ItemKey] as UserAccount ?? throw new InvalidOperationException("Endpoint requires an authenticated user.");
}
