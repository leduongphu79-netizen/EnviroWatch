using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>Dữ liệu dùng chung: vùng, luật, người đăng ký, sự kiện mẫu (kịch bản Hà Nội aqi=162, humidity=92).</summary>
public static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 5, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset Since = new(2026, 11, 5, 8, 15, 0, TimeSpan.Zero);

    public static readonly Region Hanoi = RegionCatalog.FindBySlug("hanoi")!;
    public static readonly Region Hcmc = RegionCatalog.FindBySlug("hcmc")!;

    public static readonly Guid AqiUnhealthy = AlertRuleDisplay.FindByCode("aqi-unhealthy")!.Id;
    public static readonly Guid AqiVeryUnhealthy = AlertRuleDisplay.FindByCode("aqi-very-unhealthy")!.Id;
    public static readonly Guid RespiratoryRisk = AlertRuleDisplay.FindByCode("respiratory-risk")!.Id;

    public const string RespiratoryAdvice =
        "Humid, polluted air is harder on the lungs; people with asthma or COPD should stay indoors.";

    /// <summary>Hà Nội, warning, mọi luật.</summary>
    public static readonly Subscription Alice = Sub(1, "alice@envirowatch.local", "Alice", Hanoi.Id, AlertSeverity.Warning);

    /// <summary>Hà Nội, chỉ critical.</summary>
    public static readonly Subscription Bao = Sub(2, "bao@envirowatch.local", "Bao", Hanoi.Id, AlertSeverity.Critical);

    /// <summary>HCMC — vùng khác.</summary>
    public static readonly Subscription Chi = Sub(3, "chi@envirowatch.local", "Chi", Hcmc.Id, AlertSeverity.Warning);

    /// <summary>Hà Nội nhưng đã tắt.</summary>
    public static readonly Subscription Dung = Sub(4, "dung@envirowatch.local", "Dung", Hanoi.Id, AlertSeverity.Warning, enabled: false);

    /// <summary>Hà Nội, chỉ luật respiratory-risk.</summary>
    public static readonly Subscription Em = Sub(5, "em@envirowatch.local", "Em", Hanoi.Id, AlertSeverity.Warning, rules: new[] { RespiratoryRisk });

    public static IReadOnlyList<Subscription> All => new[] { Alice, Bao, Chi, Dung, Em };

    public static Subscription Sub(
        int n, string email, string name, Guid region, string minSeverity, bool enabled = true, IReadOnlyList<Guid>? rules = null) =>
        new(
            Guid.Parse($"d0000001-0000-4000-8000-{n:D12}"),
            Guid.Parse($"c0000001-0000-4000-8000-{n:D12}"),
            email,
            name,
            region,
            minSeverity,
            rules,
            enabled);

    public static AlertTriggered AqiEvent(DateTimeOffset? since = null, double value = 162) =>
        new(Hanoi.Id, AqiUnhealthy, AlertSeverity.Warning, "aqi", value, 151, since ?? Since);

    public static AlertTriggered CriticalAqiEvent(DateTimeOffset? since = null) =>
        new(Hanoi.Id, AqiVeryUnhealthy, AlertSeverity.Critical, "aqi", 215, 201, since ?? Since);

    public static CompositeAlertTriggered RespiratoryEvent(DateTimeOffset? since = null, string advice = RespiratoryAdvice) =>
        new(
            Hanoi.Id,
            RespiratoryRisk,
            AlertSeverity.Warning,
            new List<CompositeAlertCondition>
            {
                new("aqi", 162, 101, ">="),
                new("humidity", 92, 85, ">="),
            },
            advice,
            since ?? Since);

    public static AlertNotice Notice(AlertTriggered evt) => AlertNoticeFactory.From(evt, Now).Notice!;

    public static AlertNotice Notice(CompositeAlertTriggered evt) => AlertNoticeFactory.From(evt, Now).Notice!;
}
