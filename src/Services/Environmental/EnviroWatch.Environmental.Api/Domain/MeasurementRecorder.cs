using EnviroWatch.Contracts.Events;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// Lõi xử lý một <see cref="MeasurementRecorded"/>: validate → ghi idempotent → log. Không biết gì về MassTransit
/// nên test được trực tiếp với in-memory store (kể cả giá trị NaN mà transport JSON không chở được).
/// </summary>
public sealed class MeasurementRecorder
{
    private readonly IReadingStore _store;
    private readonly TimeProvider _time;
    private readonly MeasurementValidator _validator;
    private readonly ILogger<MeasurementRecorder> _log;

    public MeasurementRecorder(
        IReadingStore store,
        TimeProvider time,
        IOptions<EnvironmentalOptions> options,
        ILogger<MeasurementRecorder> log)
    {
        _store = store;
        _time = time;
        _validator = new MeasurementValidator(options.Value.FutureTolerance);
        _log = log;
    }

    public async Task<RecordOutcome> RecordAsync(MeasurementRecorded msg, CancellationToken ct = default)
    {
        var outcome = _validator.Validate(msg, _time.GetUtcNow());

        if (!outcome.Accepted)
        {
            // Log rồi bỏ, KHÔNG throw: retry không sửa được nội dung message, chỉ làm đầy _error queue.
            _log.LogWarning(
                "Dropped measurement ({Reason}): region {RegionId}, metric {Metric}, source {Source}, timestamp {Timestamp}",
                outcome.Reason,
                msg.RegionId,
                LogText.Safe(msg.Metric),
                LogText.Safe(msg.Source),
                msg.Timestamp);

            return RecordOutcome.Rejected;
        }

        var m = outcome.Measurement!;

        if (outcome.UnitMismatch)
        {
            _log.LogWarning(
                "Unit {Unit} for {Metric} differs from the standard unit; stored as sent (region {RegionId}, source {Source})",
                LogText.Safe(m.Unit),
                m.Metric,
                m.RegionId,
                m.Source);
        }

        var result = await _store.InsertAsync(m, ct);

        if (result.Inserted)
        {
            return RecordOutcome.Inserted;
        }

        // Redelivery bình thường cho cùng giá trị — chỉ Debug. Khác giá trị nghĩa là có ai publish lại số liệu khác
        // với cùng Timestamp: bản đầu được giữ (design §13, câu 5) nên phải để lại dấu vết.
        if (result.ExistingValue is { } existing && !existing.Equals(m.Value))
        {
            _log.LogWarning(
                "Conflicting duplicate for region {RegionId}, metric {Metric} at {RecordedAt}: kept first value {KeptValue}, ignored {IgnoredValue} (source {Source})",
                m.RegionId,
                m.Metric,
                m.RecordedAt,
                existing,
                m.Value,
                m.Source);

            return RecordOutcome.ConflictingDuplicate;
        }

        _log.LogDebug(
            "Duplicate measurement ignored: region {RegionId}, metric {Metric} at {RecordedAt}",
            m.RegionId,
            m.Metric,
            m.RecordedAt);

        return RecordOutcome.Duplicate;
    }
}
