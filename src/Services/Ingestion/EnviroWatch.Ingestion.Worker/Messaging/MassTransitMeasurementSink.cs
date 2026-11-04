using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using MassTransit;

namespace EnviroWatch.Ingestion.Worker.Messaging;

/// <summary>
/// Publish MỖI metric của MỖI region thành một <see cref="MeasurementRecorded"/> lên exchange mặc định
/// của MassTransit (exchange mà Alert.Worker đã bind). Ingestion không có consumer nên không tạo queue.
/// </summary>
public sealed class MassTransitMeasurementSink : IMeasurementSink
{
    private readonly IPublishEndpoint _publish;

    public MassTransitMeasurementSink(IBus bus)
    {
        _publish = bus;
    }

    public static MeasurementRecorded ToEvent(Region region, RawMeasurement m, DateTimeOffset at) =>
        new(region.Id, m.Metric, m.Value, MetricUnits.Of(m.Metric), m.Source, at.ToUniversalTime());

    public async Task PublishAsync(Region region, IReadOnlyList<RawMeasurement> measurements, DateTimeOffset at,
        CancellationToken ct)
    {
        foreach (var m in measurements)
        {
            await _publish.Publish(ToEvent(region, m, at), ct).ConfigureAwait(false);
        }
    }
}
