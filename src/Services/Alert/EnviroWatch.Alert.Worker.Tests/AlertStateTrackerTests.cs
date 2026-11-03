using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Alert.Worker.Domain.InMemory;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Tương ứng test <c>tracker deduplicates a continuing alert and emits resolved</c> của
/// <c>prototype/tests/prototype.test.js</c>, tách thành từng hành vi riêng.
/// </summary>
public class AlertStateTrackerTests
{
    private static readonly Guid Region = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    private readonly AlertEvaluator _evaluator = new();
    private readonly InMemoryActiveAlertStore _store = new();
    private readonly AlertStateTracker _tracker;

    public AlertStateTrackerTests() => _tracker = new AlertStateTracker(_store);

    /// <summary>prototype: update 3 lần cùng điều kiện chỉ cho MỘT notification.</summary>
    [Fact]
    public async Task Deduplicates_a_continuing_alert()
    {
        var hot = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170)));

        var first = await _tracker.UpdateAsync(Region, hot, T0);
        var second = await _tracker.UpdateAsync(Region, hot, T0.AddMinutes(5));
        var third = await _tracker.UpdateAsync(Region, hot, T0.AddMinutes(10));

        Assert.Single(first.Raised);
        Assert.Empty(second.Raised);
        Assert.Empty(third.Raised);
        Assert.Empty(second.Resolved);
        Assert.Empty(third.Resolved);
        Assert.Single(await _store.GetActiveAsync(Region));
    }

    [Fact]
    public async Task Continuing_alert_refreshes_actual_value_but_keeps_since()
    {
        await _tracker.UpdateAsync(Region, _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170))), T0);
        await _tracker.UpdateAsync(
            Region,
            _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 185))),
            T0.AddMinutes(5));

        var active = Assert.Single(await _store.GetActiveAsync(Region));

        Assert.Equal(T0, active.Since);
        Assert.Equal(T0.AddMinutes(5), active.LastSeen);
        Assert.Equal(185, active.Conditions.Single().Actual);
    }

    /// <summary>prototype: <c>aqi: 170</c> rồi <c>aqi: 40</c> thì active rỗng và có event resolved.</summary>
    [Fact]
    public async Task Emits_resolved_when_the_condition_clears()
    {
        await _tracker.UpdateAsync(Region, _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170))), T0);

        var change = await _tracker.UpdateAsync(
            Region,
            _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 40))),
            T0.AddMinutes(20));

        Assert.Empty(await _store.GetActiveAsync(Region));

        var resolved = Assert.Single(change.Resolved);
        Assert.Equal("aqi-unhealthy", resolved.RuleCode);
        Assert.Equal(T0, resolved.Since);
        Assert.Equal(T0.AddMinutes(20), resolved.ResolvedAt);
        Assert.Equal(TimeSpan.FromMinutes(20), resolved.Duration);
    }

    /// <summary>prototype: sau khi resolved thì raise lại được (tổng 2 lần raised).</summary>
    [Fact]
    public async Task Can_raise_again_after_it_resolved()
    {
        var hot = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170)));
        var calm = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 40)));

        var raisedCount = 0;

        raisedCount += (await _tracker.UpdateAsync(Region, hot, T0)).Raised.Count;
        raisedCount += (await _tracker.UpdateAsync(Region, hot, T0.AddMinutes(5))).Raised.Count;
        raisedCount += (await _tracker.UpdateAsync(Region, hot, T0.AddMinutes(10))).Raised.Count;

        Assert.Equal(1, raisedCount);

        await _tracker.UpdateAsync(Region, calm, T0.AddMinutes(15));

        var again = await _tracker.UpdateAsync(Region, hot, T0.AddMinutes(20));
        raisedCount += again.Raised.Count;

        Assert.Equal(2, raisedCount);
        Assert.Equal(T0.AddMinutes(20), again.Raised.Single().Since);
    }

    [Fact]
    public async Task Resolving_one_region_does_not_touch_another()
    {
        var other = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var hot = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170)));

        await _tracker.UpdateAsync(Region, hot, T0);
        await _tracker.UpdateAsync(other, hot, T0);

        var change = await _tracker.UpdateAsync(
            Region,
            _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 40))),
            T0.AddMinutes(5));

        Assert.Single(change.Resolved);
        Assert.Empty(await _store.GetActiveAsync(Region));
        Assert.Single(await _store.GetActiveAsync(other));
    }

    [Fact]
    public async Task Raises_and_resolves_several_rules_independently()
    {
        var both = _evaluator.Evaluate(MetricSnapshot.Of(
            (EnviroMetrics.Aqi, 162),
            (EnviroMetrics.Humidity, 92)));

        var first = await _tracker.UpdateAsync(Region, both, T0);

        Assert.Equal(2, first.Raised.Count);

        // humidity tụt => composite hết, luật đơn aqi vẫn còn.
        var onlyAqi = _evaluator.Evaluate(MetricSnapshot.Of(
            (EnviroMetrics.Aqi, 162),
            (EnviroMetrics.Humidity, 50)));

        var second = await _tracker.UpdateAsync(Region, onlyAqi, T0.AddMinutes(5));

        Assert.Empty(second.Raised);
        Assert.Equal("respiratory-risk", Assert.Single(second.Resolved).RuleCode);
        Assert.Equal("aqi-unhealthy", Assert.Single(await _store.GetActiveAsync(Region)).RuleCode);
    }

    [Fact]
    public async Task Nothing_triggered_and_nothing_active_is_a_no_op()
    {
        var change = await _tracker.UpdateAsync(Region, [], T0);

        Assert.True(change.IsEmpty);
    }
}
