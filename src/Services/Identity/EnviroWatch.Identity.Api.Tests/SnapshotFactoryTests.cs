using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Rules;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Tests.Infrastructure;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Quy tắc "mục nào đang hiệu lực" và tối thiểu hóa email (docs/subscription-sync-design.md §1, §6). Thuần.</summary>
public class SnapshotFactoryTests
{
    private static readonly Guid Hanoi = RegionCatalog.FindBySlug("hanoi")!.Id;
    private static readonly Guid Hcmc = RegionCatalog.FindBySlug("hcmc")!.Id;
    private static readonly Guid Rule = AlertRuleCatalog.FindByCode("aqi-unhealthy")!.Id;

    private static PendingUser User(string status, params PendingSubscription[] subs) =>
        new(Guid.NewGuid(), "a@test.invalid", "Alice", status, 7, subs);

    private static PendingSubscription Sub(Guid region, bool enabled = true, IReadOnlyList<Guid>? rules = null, string severity = "warning") =>
        new(region, severity, rules, enabled);

    [Fact]
    public void Active_user_snapshot_carries_identity_fields_and_timestamp()
    {
        var user = User(AccountStatus.Active, Sub(Hanoi, rules: [Rule], severity: "critical"));

        var snapshot = SnapshotFactory.From(user, TestData.Now);

        Assert.Equal(user.UserId, snapshot.UserId);
        Assert.Equal(7, snapshot.Version);
        Assert.True(snapshot.Active);
        Assert.Equal("a@test.invalid", snapshot.Email);
        Assert.Equal("Alice", snapshot.DisplayName);
        Assert.Equal(TestData.Now, snapshot.Timestamp);
        var entry = Assert.Single(snapshot.Subscriptions);
        Assert.Equal((Hanoi, "critical"), (entry.RegionId, entry.MinSeverity));
        Assert.Equal([Rule], entry.RuleIds);
    }

    [Fact]
    public void Null_rule_ids_stay_null()
    {
        var snapshot = SnapshotFactory.From(User(AccountStatus.Active, Sub(Hanoi, rules: null)), TestData.Now);

        Assert.Null(Assert.Single(snapshot.Subscriptions).RuleIds);
    }

    [Fact]
    public void Only_enabled_subscriptions_are_published()
    {
        var snapshot = SnapshotFactory.From(User(AccountStatus.Active, Sub(Hanoi, enabled: false), Sub(Hcmc)), TestData.Now);

        Assert.Equal(Hcmc, Assert.Single(snapshot.Subscriptions).RegionId);
    }

    [Fact]
    public void Disabled_user_publishes_nothing_and_no_address()
    {
        var snapshot = SnapshotFactory.From(User(AccountStatus.Disabled, Sub(Hanoi), Sub(Hcmc)), TestData.Now);

        Assert.False(snapshot.Active);
        Assert.Empty(snapshot.Subscriptions);
        Assert.Null(snapshot.Email);
        Assert.Null(snapshot.DisplayName);
    }

    [Fact]
    public void Active_user_without_subscriptions_publishes_no_address()
    {
        var snapshot = SnapshotFactory.From(User(AccountStatus.Active), TestData.Now);

        Assert.True(snapshot.Active);
        Assert.Empty(snapshot.Subscriptions);
        Assert.Null(snapshot.Email);
        Assert.Null(snapshot.DisplayName);
    }

    [Fact]
    public void Active_user_with_only_disabled_subscriptions_publishes_no_address()
    {
        var snapshot = SnapshotFactory.From(User(AccountStatus.Active, Sub(Hanoi, enabled: false)), TestData.Now);

        Assert.Empty(snapshot.Subscriptions);
        Assert.Null(snapshot.Email);
    }

    [Fact]
    public void Entry_order_is_deterministic()
    {
        var a = SnapshotFactory.From(User(AccountStatus.Active, Sub(Hanoi), Sub(Hcmc)), TestData.Now);
        var b = SnapshotFactory.From(User(AccountStatus.Active, Sub(Hcmc), Sub(Hanoi)), TestData.Now);

        Assert.Equal(a.Subscriptions.Select(s => s.RegionId), b.Subscriptions.Select(s => s.RegionId));
    }
}
