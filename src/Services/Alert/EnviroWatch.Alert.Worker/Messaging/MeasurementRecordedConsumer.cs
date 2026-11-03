using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Contracts.Events;
using MassTransit;

namespace EnviroWatch.Alert.Worker.Messaging;

/// <summary>
/// Lớp vỏ mỏng quanh <see cref="AlertProcessingService"/>: nhận một số đo từ RabbitMQ,
/// loại dữ liệu rác rồi giao cho lõi xử lý.
/// </summary>
public sealed class MeasurementRecordedConsumer : IConsumer<MeasurementRecorded>
{
    private readonly AlertProcessingService _processing;
    private readonly ILogger<MeasurementRecordedConsumer> _log;

    public MeasurementRecordedConsumer(
        AlertProcessingService processing,
        ILogger<MeasurementRecordedConsumer> log)
    {
        _processing = processing;
        _log = log;
    }

    public async Task Consume(ConsumeContext<MeasurementRecorded> context)
    {
        var msg = context.Message;

        // Dữ liệu rác: log rồi bỏ qua. KHÔNG throw, vì retry cũng không sửa được nội dung message.
        if (!MetricCatalog.IsKnown(msg.Metric))
        {
            _log.LogWarning(
                "Bỏ qua measurement với metric lạ '{Metric}' (region {RegionId}, source {Source})",
                msg.Metric,
                msg.RegionId,
                msg.Source);

            return;
        }

        if (!double.IsFinite(msg.Value))
        {
            _log.LogWarning(
                "Bỏ qua measurement {Metric} có giá trị không hợp lệ ({Value}) ở region {RegionId}",
                msg.Metric,
                msg.Value,
                msg.RegionId);

            return;
        }

        var change = await _processing.HandleAsync(
            msg.RegionId,
            msg.Metric,
            msg.Value,
            msg.Timestamp,
            context.CancellationToken);

        if (change.IsEmpty)
        {
            _log.LogDebug(
                "{Metric}={Value} ở region {RegionId}: không có thay đổi trạng thái cảnh báo",
                msg.Metric,
                msg.Value,
                msg.RegionId);
        }
    }
}
