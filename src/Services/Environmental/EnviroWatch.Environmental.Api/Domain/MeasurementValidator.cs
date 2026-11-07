using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Lọc dữ liệu rác trước khi ghi (design §2.3). Thuần: chỉ cần "bây giờ" từ ngoài truyền vào.</summary>
public sealed class MeasurementValidator
{
    public const int MaxSourceLength = 64;
    public const int MaxUnitLength = 16;

    private readonly TimeSpan _futureTolerance;

    public MeasurementValidator(TimeSpan futureTolerance)
    {
        _futureTolerance = futureTolerance;
    }

    public ValidationOutcome Validate(MeasurementRecorded msg, DateTimeOffset now)
    {
        // Message deserialize từ JSON nên các trường "không null" vẫn có thể null.
        if (RegionCatalog.FindById(msg.RegionId) is null)
        {
            // Dòng của vùng lạ không truy cập được qua API (API tra theo catalog) — chỉ chiếm chỗ.
            return ValidationOutcome.Reject(RejectionReason.UnknownRegion);
        }

        if (msg.Metric is null || !EnviroMetrics.All.Contains(msg.Metric))
        {
            return ValidationOutcome.Reject(RejectionReason.UnknownMetric);
        }

        if (!double.IsFinite(msg.Value))
        {
            return ValidationOutcome.Reject(RejectionReason.NonFiniteValue);
        }

        if (msg.Timestamp == default)
        {
            return ValidationOutcome.Reject(RejectionReason.MissingTimestamp);
        }

        // "Current" = dòng có recorded_at lớn nhất, nên một số đo đề ngày tương lai sẽ chiếm chỗ
        // "hiện tại" mãi mãi. Dung sai chỉ để hấp thụ lệch đồng hồ giữa các container.
        if (msg.Timestamp > now + _futureTolerance)
        {
            return ValidationOutcome.Reject(RejectionReason.FutureTimestamp);
        }

        // Source/Unit đi thẳng ra API: chặn ở cửa thay vì phải làm sạch ở mọi chỗ đọc.
        if (!IsCleanText(msg.Source, MaxSourceLength, allowEmpty: false))
        {
            return ValidationOutcome.Reject(RejectionReason.InvalidSource);
        }

        if (!IsCleanText(msg.Unit, MaxUnitLength, allowEmpty: true))
        {
            return ValidationOutcome.Reject(RejectionReason.InvalidUnit);
        }

        var expectedUnit = MetricDefinitions.Find(msg.Metric)!.Unit;
        var measurement = new Measurement(
            msg.RegionId,
            msg.Metric,
            TimePrecision.ToStorage(msg.Timestamp),
            msg.Value,
            msg.Unit!,
            msg.Source!,
            TimePrecision.ToStorage(now));

        return ValidationOutcome.Accept(measurement, unitMismatch: !string.Equals(msg.Unit, expectedUnit, StringComparison.Ordinal));
    }

    private static bool IsCleanText(string? text, int maxLength, bool allowEmpty)
    {
        if (text is null || text.Length > maxLength || (!allowEmpty && text.Length == 0))
        {
            return false;
        }

        foreach (var c in text)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }
}
