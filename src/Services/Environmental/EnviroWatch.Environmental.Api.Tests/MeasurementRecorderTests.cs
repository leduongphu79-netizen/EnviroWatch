using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Environmental.Api.Tests;

public class MeasurementRecorderTests
{
    private readonly InMemoryReadingStore _store = new();
    private readonly CapturingLoggerProvider _logs = new();
    private readonly MeasurementRecorder _recorder;

    public MeasurementRecorderTests()
    {
        var factory = LoggerFactory.Create(b => b.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace));
        _recorder = new MeasurementRecorder(
            _store,
            new ManualTimeProvider(TestData.Now),
            Options.Create(new EnvironmentalOptions()),
            factory.CreateLogger<MeasurementRecorder>());
    }

    [Fact]
    public async Task Same_region_metric_timestamp_three_times_creates_one_row()
    {
        var msg = TestData.Msg();

        Assert.Equal(RecordOutcome.Inserted, await _recorder.RecordAsync(msg));
        Assert.Equal(RecordOutcome.Duplicate, await _recorder.RecordAsync(msg));
        Assert.Equal(RecordOutcome.Duplicate, await _recorder.RecordAsync(msg with { Source = "waqi" }));

        Assert.Single(_store.Rows);
        Assert.Empty(_logs.At(LogLevel.Warning));
    }

    [Fact]
    public async Task Timestamps_differing_below_one_microsecond_are_the_same_key()
    {
        var micro = TimePrecision.ToStorage(TestData.Now.AddMinutes(-1));
        await _recorder.RecordAsync(TestData.Msg(at: micro.AddTicks(1)));
        await _recorder.RecordAsync(TestData.Msg(at: micro.AddTicks(9)));
        Assert.Single(_store.Rows);

        await _recorder.RecordAsync(TestData.Msg(at: micro.AddTicks(10))); // micro giây kế → khóa mới
        Assert.Equal(2, _store.Rows.Count);
    }

    [Fact]
    public async Task Same_key_different_value_keeps_the_first_and_logs_a_warning()
    {
        await _recorder.RecordAsync(TestData.Msg(value: 162));
        var outcome = await _recorder.RecordAsync(TestData.Msg(value: 40));

        Assert.Equal(RecordOutcome.ConflictingDuplicate, outcome);
        Assert.Equal(162, Assert.Single(_store.Rows).Value);
        var warning = Assert.Single(_logs.At(LogLevel.Warning));
        Assert.Contains("kept first value 162", warning);
        Assert.Contains("ignored 40", warning);
    }

    [Fact]
    public async Task Rejected_message_is_logged_not_thrown_and_a_later_valid_message_still_works()
    {
        Assert.Equal(RecordOutcome.Rejected, await _recorder.RecordAsync(TestData.Msg(metric: "radon")));
        Assert.Equal(RecordOutcome.Rejected, await _recorder.RecordAsync(TestData.Msg(value: double.NaN)));
        Assert.Equal(RecordOutcome.Inserted, await _recorder.RecordAsync(TestData.Msg()));

        Assert.Single(_store.Rows);
        Assert.Equal(2, _logs.At(LogLevel.Warning).Count());
    }

    [Fact]
    public async Task Log_line_for_a_junk_message_cannot_forge_new_log_lines()
    {
        await _recorder.RecordAsync(TestData.Msg(metric: "aqi\r\n[Error] forged line"));

        var warning = Assert.Single(_logs.At(LogLevel.Warning));
        Assert.DoesNotContain("\n", warning);
        Assert.DoesNotContain("\r", warning);
    }

    [Fact]
    public async Task Unit_mismatch_is_stored_and_warned()
    {
        var outcome = await _recorder.RecordAsync(TestData.Msg(metric: "temperature", value: 86, unit: "°F"));

        Assert.Equal(RecordOutcome.Inserted, outcome);
        Assert.Contains("differs from the standard unit", Assert.Single(_logs.At(LogLevel.Warning)));
    }
}
