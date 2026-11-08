using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Bảng quy tắc dữ liệu hỏng (docs/subscription-sync-design.md §3.4). Thuần.</summary>
public class SnapshotValidatorTests
{
    private const string Address = "a@test.invalid";

    private static readonly Guid User = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid UnknownRegion = Guid.Parse("b0000001-0000-4000-8000-000000000999");
    private static readonly Guid UnknownRule = Guid.Parse("a1000001-0000-4000-8000-000000000999");

    private static UserSubscriptionEntry Entry(Guid region, string severity = "warning", IReadOnlyList<Guid>? rules = null) => new(region, severity, rules);

    private static UserSubscriptionsSnapshot Snapshot(params UserSubscriptionEntry[] entries) =>
        new(User, 5, true, entries.Length > 0 ? Address : null, entries.Length > 0 ? "Alice" : null, entries, TestData.Now);

    private static SubscriptionSyncPlan Accepted(UserSubscriptionsSnapshot snapshot)
    {
        var result = SnapshotValidator.Validate(snapshot);
        Assert.True(result.Plan is not null, $"rejected: {result.RejectReason}");
        return result.Plan!;
    }

    private static void AssertRejected(UserSubscriptionsSnapshot snapshot)
    {
        var result = SnapshotValidator.Validate(snapshot);
        Assert.Null(result.Plan);
        Assert.False(string.IsNullOrEmpty(result.RejectReason));
    }

    [Fact]
    public void Valid_snapshot_becomes_a_plan_with_every_field()
    {
        var plan = Accepted(Snapshot(Entry(TestData.Hanoi.Id, "critical", [TestData.AqiUnhealthy])));

        Assert.Equal((User, 5L, Address, "Alice"), (plan.UserId, plan.Version, plan.Email, plan.DisplayName));
        var entry = Assert.Single(plan.Entries);
        Assert.Equal((TestData.Hanoi.Id, "critical"), (entry.RegionId, entry.MinSeverity));
        Assert.Equal([TestData.AqiUnhealthy], entry.RuleIds);
    }

    [Fact]
    public void Null_rule_ids_mean_every_rule_and_stay_null()
    {
        Assert.Null(Assert.Single(Accepted(Snapshot(Entry(TestData.Hanoi.Id))).Entries).RuleIds);
    }

    [Fact]
    public void Empty_list_of_an_active_user_is_a_valid_plan_that_retires_everything()
    {
        var plan = Accepted(Snapshot());

        Assert.Empty(plan.Entries);
        Assert.Null(plan.Email);
    }

    [Fact]
    public void Empty_user_id_rejects_the_whole_snapshot() => AssertRejected(Snapshot(Entry(TestData.Hanoi.Id)) with { UserId = Guid.Empty });

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Version_below_one_rejects_the_whole_snapshot(long version) => AssertRejected(Snapshot(Entry(TestData.Hanoi.Id)) with { Version = version });

    [Fact]
    public void Missing_list_rejects_the_whole_snapshot() => AssertRejected(Snapshot() with { Subscriptions = null! });

    [Fact]
    public void More_entries_than_regions_rejects_the_whole_snapshot()
    {
        var entries = Enumerable.Range(0, RegionCatalog.All.Count + 1).Select(_ => Entry(TestData.Hanoi.Id)).ToArray();

        AssertRejected(Snapshot(entries));
    }

    [Fact]
    public void Exactly_as_many_entries_as_regions_is_accepted()
    {
        var plan = Accepted(Snapshot(RegionCatalog.All.Select(r => Entry(r.Id)).ToArray()));

        Assert.Equal(RegionCatalog.All.Count, plan.Entries.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-address")]
    [InlineData("a@test.invalid\r\nBcc: x@y.test")]
    [InlineData("\"q\"@test.invalid")]
    public void Bad_address_with_entries_rejects_the_whole_snapshot(string? email)
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id)) with { Email = email });

        Assert.Null(result.Plan);
        if (!string.IsNullOrEmpty(email))
        {
            Assert.DoesNotContain(email, result.RejectReason); // lý do vào log: không được chép lại địa chỉ
        }
    }

    [Fact]
    public void Bad_address_without_entries_is_irrelevant()
    {
        Assert.Null(Accepted(Snapshot() with { Email = "not-an-address" }).Email);
    }

    [Fact]
    public void Inactive_user_with_entries_is_treated_as_empty()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id)) with { Active = false });

        Assert.Empty(result.Plan!.Entries);
        Assert.Null(result.Plan.Email);
        Assert.Single(result.Dropped);
    }

    [Fact]
    public void Inactive_user_is_applied_even_with_a_bad_address()
    {
        Assert.Empty(Accepted(new UserSubscriptionsSnapshot(User, 5, false, "garbage", null, [], TestData.Now)).Entries);
    }

    [Fact]
    public void Unknown_region_drops_only_that_entry()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(UnknownRegion), Entry(TestData.Hcmc.Id)));

        Assert.Equal(TestData.Hcmc.Id, Assert.Single(result.Plan!.Entries).RegionId);
        Assert.Contains(UnknownRegion.ToString(), Assert.Single(result.Dropped));
    }

    [Theory]
    [InlineData("info")]
    [InlineData("Warning")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_severity_drops_only_that_entry(string? severity)
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id, severity!), Entry(TestData.Hcmc.Id)));

        Assert.Equal(TestData.Hcmc.Id, Assert.Single(result.Plan!.Entries).RegionId);
    }

    [Fact]
    public void Severity_in_a_drop_message_cannot_forge_a_log_line()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id, "x\r\n[FTL] forged")));

        Assert.DoesNotContain('\n', Assert.Single(result.Dropped));
    }

    [Fact]
    public void Null_entry_drops_only_that_entry()
    {
        var result = SnapshotValidator.Validate(Snapshot(null!, Entry(TestData.Hcmc.Id)));

        Assert.Equal(TestData.Hcmc.Id, Assert.Single(result.Plan!.Entries).RegionId);
    }

    [Fact]
    public void Duplicate_region_keeps_the_first_entry()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id, "critical"), Entry(TestData.Hanoi.Id, "warning")));

        Assert.Equal("critical", Assert.Single(result.Plan!.Entries).MinSeverity);
        Assert.Single(result.Dropped);
    }

    [Fact]
    public void Empty_rule_list_drops_the_entry_and_never_becomes_every_rule()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id, rules: [])));

        Assert.Empty(result.Plan!.Entries);
        Assert.Null(result.Plan.Email);
    }

    [Fact]
    public void Unknown_rule_is_removed_and_the_known_rules_stay()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id, rules: [UnknownRule, TestData.AqiUnhealthy])));

        Assert.Equal([TestData.AqiUnhealthy], Assert.Single(result.Plan!.Entries).RuleIds);
        Assert.Contains(UnknownRule.ToString(), Assert.Single(result.Dropped));
    }

    [Fact]
    public void Only_unknown_rules_drops_the_entry_and_never_leaves_an_empty_list()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(TestData.Hanoi.Id, rules: [UnknownRule])));

        Assert.Empty(result.Plan!.Entries);
        Assert.Equal(2, result.Dropped.Count);
    }

    [Fact]
    public void Duplicate_rules_are_collapsed()
    {
        var plan = Accepted(Snapshot(Entry(TestData.Hanoi.Id, rules: [TestData.AqiUnhealthy, TestData.AqiUnhealthy])));

        Assert.Equal([TestData.AqiUnhealthy], Assert.Single(plan.Entries).RuleIds);
    }

    [Fact]
    public void Display_name_is_sanitized_and_truncated()
    {
        var plan = Accepted(Snapshot(Entry(TestData.Hanoi.Id)) with { DisplayName = "Al\r\nBcc: x‮" + new string('y', 300) });

        Assert.DoesNotContain('\r', plan.DisplayName);
        Assert.DoesNotContain('‮', plan.DisplayName);
        Assert.True(plan.DisplayName.Length <= 101);
    }

    [Fact]
    public void Drop_messages_never_contain_the_address()
    {
        var result = SnapshotValidator.Validate(Snapshot(Entry(UnknownRegion), Entry(TestData.Hanoi.Id, "bad"), Entry(TestData.Hcmc.Id, rules: [])));

        Assert.Equal(3, result.Dropped.Count);
        Assert.All(result.Dropped, d => Assert.DoesNotContain(Address, d));
    }
}
