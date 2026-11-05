using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

public class RecipientSelectorTests
{
    [Fact]
    public void Warning_in_hanoi_goes_only_to_enabled_hanoi_warning_subscribers_without_rule_filter()
    {
        var selected = RecipientSelector.Select(TestData.Notice(TestData.AqiEvent()), TestData.All);

        // Alice: đúng. Bao: chỉ critical. Chi: HCMC. Dung: tắt. Em: chỉ respiratory-risk.
        Assert.Equal(new[] { TestData.Alice }, selected);
    }

    [Fact]
    public void Rule_filter_lets_only_listed_rules_through()
    {
        var selected = RecipientSelector.Select(TestData.Notice(TestData.RespiratoryEvent()), TestData.All);

        Assert.Equal(new[] { TestData.Alice, TestData.Em }, selected);
    }

    [Fact]
    public void Critical_reaches_critical_only_subscribers_too()
    {
        var selected = RecipientSelector.Select(TestData.Notice(TestData.CriticalAqiEvent()), TestData.All);

        Assert.Equal(new[] { TestData.Alice, TestData.Bao }, selected);
    }

    [Fact]
    public void Other_region_subscribers_never_receive()
    {
        var hcmcEvent = TestData.AqiEvent() with { RegionId = TestData.Hcmc.Id };

        var selected = RecipientSelector.Select(TestData.Notice(hcmcEvent), TestData.All);

        Assert.Equal(new[] { TestData.Chi }, selected);
    }

    [Fact]
    public void Same_user_twice_for_a_region_is_notified_once()
    {
        var duplicate = TestData.Alice with { Id = Guid.NewGuid() };

        var selected = RecipientSelector.Select(TestData.Notice(TestData.AqiEvent()), new[] { TestData.Alice, duplicate });

        Assert.Single(selected);
    }
}
