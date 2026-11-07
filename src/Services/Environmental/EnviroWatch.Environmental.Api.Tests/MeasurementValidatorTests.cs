using EnviroWatch.Contracts.Events;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;

namespace EnviroWatch.Environmental.Api.Tests;

public class MeasurementValidatorTests
{
    private static readonly DateTimeOffset Now = TestData.Now;
    private readonly MeasurementValidator _validator = new(TimeSpan.FromMinutes(5));

    [Fact]
    public void Valid_message_is_accepted_and_timestamp_is_utc_truncated_to_microseconds()
    {
        var local = new DateTimeOffset(2026, 11, 7, 10, 15, 2, TimeSpan.FromHours(7)).AddTicks(1_234_567);
        var outcome = _validator.Validate(TestData.Msg(at: local), Now);

        Assert.True(outcome.Accepted);
        var m = outcome.Measurement!;
        Assert.Equal(TimeSpan.Zero, m.RecordedAt.Offset);
        Assert.Equal(local.UtcTicks - 7, m.RecordedAt.UtcTicks); // 1_234_567 tick → cắt 7 tick (dưới 1 µs)
        Assert.Equal(0, m.ReceivedAt.UtcTicks % 10);
        Assert.False(outcome.UnitMismatch);
    }

    [Fact]
    public void Timestamp_exactly_now_plus_5_minutes_is_accepted()
    {
        var outcome = _validator.Validate(TestData.Msg(at: Now + TimeSpan.FromMinutes(5)), Now);
        Assert.True(outcome.Accepted);
    }

    [Fact]
    public void Timestamp_now_plus_5_minutes_plus_1_second_is_rejected()
    {
        var outcome = _validator.Validate(TestData.Msg(at: Now + TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1)), Now);
        Assert.Equal(RejectionReason.FutureTimestamp, outcome.Reason);
    }

    [Fact]
    public void Old_timestamps_are_accepted_because_late_messages_are_legitimate()
    {
        Assert.True(_validator.Validate(TestData.Msg(at: Now - TimeSpan.FromDays(3)), Now).Accepted);
    }

    [Theory]
    [InlineData("pm2.5")]
    [InlineData("AQI")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_metric_is_rejected(string? metric)
    {
        var msg = TestData.Msg() with { Metric = metric! };
        Assert.Equal(RejectionReason.UnknownMetric, _validator.Validate(msg, Now).Reason);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Non_finite_value_is_rejected(double value)
    {
        Assert.Equal(RejectionReason.NonFiniteValue, _validator.Validate(TestData.Msg(value: value), Now).Reason);
    }

    [Fact]
    public void Region_not_in_catalog_is_rejected()
    {
        var msg = TestData.Msg() with { RegionId = Guid.Parse("b0000001-0000-4000-8000-000000000099") };
        Assert.Equal(RejectionReason.UnknownRegion, _validator.Validate(msg, Now).Reason);
    }

    [Fact]
    public void Missing_timestamp_is_rejected()
    {
        var msg = TestData.Msg() with { Timestamp = default };
        Assert.Equal(RejectionReason.MissingTimestamp, _validator.Validate(msg, Now).Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("open-meteo\r\nInjected: yes")]
    [InlineData("tab\tsource")]
    public void Bad_source_is_rejected(string? source)
    {
        var msg = TestData.Msg() with { Source = source! };
        Assert.Equal(RejectionReason.InvalidSource, _validator.Validate(msg, Now).Reason);
    }

    [Fact]
    public void Source_length_limit_is_64()
    {
        Assert.True(_validator.Validate(TestData.Msg(source: new string('s', 64)), Now).Accepted);
        Assert.Equal(RejectionReason.InvalidSource, _validator.Validate(TestData.Msg(source: new string('s', 65)), Now).Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("µg/m³\n")]
    [InlineData("12345678901234567")]
    public void Bad_unit_is_rejected(string? unit)
    {
        var msg = TestData.Msg() with { Unit = unit! };
        Assert.Equal(RejectionReason.InvalidUnit, _validator.Validate(msg, Now).Reason);
    }

    [Fact]
    public void Different_unit_is_still_accepted_but_flagged()
    {
        var outcome = _validator.Validate(TestData.Msg(metric: "temperature", value: 30, unit: "°F"), Now);
        Assert.True(outcome.Accepted);
        Assert.True(outcome.UnitMismatch);
        Assert.Equal("°F", outcome.Measurement!.Unit);
    }

    [Fact]
    public void Empty_unit_is_the_standard_for_aqi_and_uv()
    {
        Assert.False(_validator.Validate(TestData.Msg(metric: "aqi", unit: ""), Now).UnitMismatch);
        Assert.False(_validator.Validate(TestData.Msg(metric: "uv", value: 5, unit: ""), Now).UnitMismatch);
    }
}
