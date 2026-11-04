using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;

namespace EnviroWatch.Ingestion.Worker.Messaging;

/// <summary>Nơi nhận số đo đã chọn của một region (thật: MassTransit; test: harness / bộ đếm).</summary>
public interface IMeasurementSink
{
    /// <param name="at">Thời điểm poll — trở thành <c>MeasurementRecorded.Timestamp</c> của mọi số đo.</param>
    Task PublishAsync(Region region, IReadOnlyList<RawMeasurement> measurements, DateTimeOffset at, CancellationToken ct);
}
