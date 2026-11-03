namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Lõi xử lý một số đo: cập nhật snapshot → đánh giá luật → so khớp trạng thái → đẩy ra sink.
/// Không phụ thuộc RabbitMQ / EF Core, nên chạy được bằng unit test thuần.
/// </summary>
public sealed class AlertProcessingService
{
    private readonly IRegionReadingStore _readings;
    private readonly IAlertEvaluator _evaluator;
    private readonly AlertStateTracker _tracker;
    private readonly IAlertSink _sink;

    public AlertProcessingService(
        IRegionReadingStore readings,
        IAlertEvaluator evaluator,
        AlertStateTracker tracker,
        IAlertSink sink)
    {
        _readings = readings;
        _evaluator = evaluator;
        _tracker = tracker;
        _sink = sink;
    }

    /// <summary>
    /// Xử lý một <c>MeasurementRecorded</c>. Metric lạ hoặc giá trị NaN/Infinity bị bỏ qua
    /// (trả về <see cref="AlertStateChange.Empty"/>) để không làm hỏng snapshot.
    /// </summary>
    public async Task<AlertStateChange> HandleAsync(
        Guid regionId,
        string metric,
        double value,
        DateTimeOffset at,
        CancellationToken ct = default)
    {
        if (!MetricCatalog.IsKnown(metric) || !double.IsFinite(value))
        {
            return AlertStateChange.Empty;
        }

        var snapshot = await _readings.ApplyAsync(regionId, metric, value, at, ct);
        var triggered = _evaluator.Evaluate(snapshot);
        var change = await _tracker.UpdateAsync(regionId, triggered, at, ct);

        foreach (var raised in change.Raised)
        {
            await _sink.AlertRaisedAsync(raised, ct);
        }

        foreach (var resolved in change.Resolved)
        {
            await _sink.AlertResolvedAsync(resolved, ct);
        }

        return change;
    }
}
