using EnviroWatch.Identity.Api.Domain.Rules;

namespace EnviroWatch.Identity.Api.Domain.Subscriptions;

/// <summary>Thân <c>PUT /me/subscriptions/{region}</c> như client gửi (chưa kiểm).</summary>
/// <param name="Rules">Thiếu hoặc <c>null</c> = mọi luật. <c>[]</c> là lỗi (mơ hồ).</param>
public sealed record SubscriptionInput(string? MinSeverity, IReadOnlyList<string?>? Rules, bool? Enabled);

public sealed record ValidSubscription(string MinSeverity, IReadOnlyList<Guid>? RuleIds, bool Enabled);

/// <summary>Kiểm subscription (design §8.1). Thuần.</summary>
public static class SubscriptionValidator
{
    public static (IdentityError Error, ValidSubscription? Value) Validate(SubscriptionInput input)
    {
        var minSeverity = input.MinSeverity ?? Severity.Warning;
        if (!Severity.IsValid(minSeverity))
        {
            return (IdentityError.InvalidSeverity, null);
        }

        IReadOnlyList<Guid>? ruleIds = null;
        if (input.Rules is not null)
        {
            if (input.Rules.Count == 0 || input.Rules.Count > AlertRuleCatalog.All.Count)
            {
                return (IdentityError.InvalidRules, null);
            }

            var found = new List<AlertRuleInfo>(input.Rules.Count);
            foreach (var code in input.Rules)
            {
                var rule = code is null ? null : AlertRuleCatalog.FindByCode(code);
                if (rule is null || found.Contains(rule))
                {
                    return (IdentityError.InvalidRules, null);
                }

                found.Add(rule);
            }

            // Subscription không bao giờ kích hoạt (ví dụ chỉ aqi-unhealthy mà đòi critical) gần như chắc chắn là nhầm của
            // người dùng: báo ngay thay vì để họ chờ một cái mail không bao giờ đến.
            if (!found.Any(r => Severity.Rank(r.Severity) >= Severity.Rank(minSeverity)))
            {
                return (IdentityError.IneffectiveSubscription, null);
            }

            ruleIds = found.Select(r => r.Id).OrderBy(AlertRuleCatalog.OrderOf).ToArray();
        }

        return (IdentityError.None, new ValidSubscription(minSeverity, ruleIds, input.Enabled ?? true));
    }
}
