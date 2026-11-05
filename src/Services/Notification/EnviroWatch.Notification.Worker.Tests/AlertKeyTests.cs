using System.Text.Json;
using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using MassTransit.Serialization;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Khóa chống trùng phụ thuộc vào <c>Timestamp</c> của event (điều kiện bổ sung 2): nó phải sống sót
/// qua serialize/deserialize của MassTransit và qua chuẩn hóa UTC / micro giây.
/// </summary>
public class AlertKeyTests
{
    private static readonly DateTimeOffset SubMicro = new DateTimeOffset(2026, 11, 5, 8, 15, 0, TimeSpan.Zero).AddTicks(1234567);

    [Fact]
    public void Since_is_truncated_to_microseconds()
    {
        var key = AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, SubMicro);

        Assert.Equal(SubMicro.AddTicks(-7), key.Since);
        Assert.Equal(0, key.Since.UtcTicks % 10);
    }

    [Fact]
    public void Timestamps_less_than_a_microsecond_apart_give_the_same_key()
    {
        var a = AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, SubMicro);
        var b = AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, SubMicro.AddTicks(2));

        Assert.Equal(a, b);
    }

    [Fact]
    public void Same_instant_in_another_offset_gives_the_same_key_in_utc()
    {
        var utc = AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, SubMicro);
        var hanoiTime = AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, SubMicro.ToOffset(TimeSpan.FromHours(7)));

        Assert.Equal(utc, hanoiTime);
        Assert.Equal(TimeSpan.Zero, hanoiTime.Since.Offset);
    }

    [Fact]
    public void Different_rule_region_or_episode_gives_a_different_key()
    {
        var key = AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, TestData.Since);

        Assert.NotEqual(key, AlertKey.Create(TestData.RespiratoryRisk, TestData.Hanoi.Id, TestData.Since));
        Assert.NotEqual(key, AlertKey.Create(TestData.AqiUnhealthy, TestData.Hcmc.Id, TestData.Since));
        Assert.NotEqual(key, AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, TestData.Since.AddMinutes(30)));
    }

    [Fact]
    public void AlertTriggered_timestamp_survives_masstransit_json_round_trip_with_full_precision()
    {
        var original = TestData.AqiEvent(SubMicro.ToOffset(TimeSpan.FromHours(7)));

        var json = JsonSerializer.Serialize(original, SystemTextJsonMessageSerializer.Options);
        var copy = JsonSerializer.Deserialize<AlertTriggered>(json, SystemTextJsonMessageSerializer.Options)!;

        Assert.Equal(original.Timestamp.UtcTicks, copy.Timestamp.UtcTicks);
        Assert.Equal(original.Timestamp.Offset, copy.Timestamp.Offset);
        Assert.Equal(TestData.Notice(original).Key, TestData.Notice(copy).Key);
    }

    [Fact]
    public void CompositeAlertTriggered_timestamp_survives_masstransit_json_round_trip()
    {
        var original = TestData.RespiratoryEvent(SubMicro);

        var json = JsonSerializer.Serialize(original, SystemTextJsonMessageSerializer.Options);
        var copy = JsonSerializer.Deserialize<CompositeAlertTriggered>(json, SystemTextJsonMessageSerializer.Options)!;

        Assert.Equal(original.Timestamp.UtcTicks, copy.Timestamp.UtcTicks);
        Assert.Equal(TestData.Notice(original).Key, TestData.Notice(copy).Key);
    }

    [Fact]
    public void Hand_written_json_like_the_manual_publish_script_gives_the_same_key()
    {
        // Payload "message" mà script publish thủ công (Bước 3) sẽ gửi: camelCase, ISO-8601 7 chữ số.
        const string json = """
            {"regionId":"b0000001-0000-4000-8000-000000000001","ruleId":"a1000001-0000-4000-8000-000000000001",
             "severity":"warning","metric":"aqi","value":162,"threshold":151,"timestamp":"2026-11-05T08:15:00.1234567+00:00"}
            """;

        var evt = JsonSerializer.Deserialize<AlertTriggered>(json, SystemTextJsonMessageSerializer.Options)!;

        Assert.Equal(SubMicro, evt.Timestamp);
        Assert.Equal(AlertKey.Create(TestData.AqiUnhealthy, TestData.Hanoi.Id, SubMicro), TestData.Notice(evt).Key);
    }
}
