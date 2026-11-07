using EnviroWatch.Contracts.Events;
using EnviroWatch.Environmental.Api.Domain;
using MassTransit;

namespace EnviroWatch.Environmental.Api.Messaging;

/// <summary>
/// Vỏ mỏng quanh <see cref="MeasurementRecorder"/>. Message rác được lõi log rồi bỏ (không throw); chỉ lỗi hạ
/// tầng (DB sập) mới ném ra để MassTransit retry rồi chuyển vào <c>_error</c>.
/// </summary>
public sealed class MeasurementRecordedConsumer : IConsumer<MeasurementRecorded>
{
    private readonly MeasurementRecorder _recorder;

    public MeasurementRecordedConsumer(MeasurementRecorder recorder)
    {
        _recorder = recorder;
    }

    public Task Consume(ConsumeContext<MeasurementRecorded> context) =>
        _recorder.RecordAsync(context.Message, context.CancellationToken);
}
