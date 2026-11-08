namespace EnviroWatch.Contracts.Events;

/// <summary>Một vùng người dùng đang đăng ký nhận cảnh báo (mục đang hiệu lực của <see cref="UserSubscriptionsSnapshot"/>).</summary>
/// <param name="RegionId">Guid của <c>RegionCatalog</c>.</param>
/// <param name="MinSeverity"><c>warning</c> hoặc <c>critical</c>.</param>
/// <param name="RuleIds"><c>null</c> = mọi luật; ngược lại 1..11 Guid luật. KHÔNG BAO GIỜ rỗng.</param>
public record UserSubscriptionEntry(
    Guid RegionId,
    string MinSeverity,
    IReadOnlyList<Guid>? RuleIds);
