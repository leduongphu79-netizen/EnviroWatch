namespace EnviroWatch.Identity.Api.Domain.Subscriptions;

/// <summary>
/// Một dòng <c>subscriptions</c>. Cùng ngữ nghĩa với <c>Subscription</c> của Notification (design §8.3):
/// <paramref name="RuleIds"/> = <c>null</c> nghĩa là mọi luật; một người một subscription mỗi vùng.
/// </summary>
public sealed record UserSubscription(
    Guid Id,
    Guid UserId,
    Guid RegionId,
    string MinSeverity,
    IReadOnlyList<Guid>? RuleIds,
    bool Enabled,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
