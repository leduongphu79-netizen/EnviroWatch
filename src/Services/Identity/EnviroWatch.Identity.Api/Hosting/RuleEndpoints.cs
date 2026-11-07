using EnviroWatch.Identity.Api.Domain.Rules;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary><c>GET /alert-rules</c> — ẩn danh: danh mục luật để Vue vẽ lựa chọn "Unhealthy (AQI ≥ 151)". Không có dữ liệu người dùng.</summary>
public static class RuleEndpoints
{
    private static readonly AlertRuleDto[] Rules = AlertRuleCatalog.All.Select(AlertRuleDto.Create).ToArray();

    public static RouteGroupBuilder MapRuleEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/alert-rules", () => Results.Ok(Rules)).AllowAnonymous();
        return v1;
    }
}
