using EnviroWatch.Alert.Worker.Domain;
using MassTransit;

namespace EnviroWatch.Alert.Worker.Messaging;

/// <summary>
/// Đưa alert ra ngoài: ghi lịch sử rồi publish event của contract lên RabbitMQ.
/// </summary>
public sealed class MassTransitAlertSink : IAlertSink
{
    private readonly IPublishEndpoint _publisher;
    private readonly IAlertHistoryStore _history;
    private readonly ILogger<MassTransitAlertSink> _log;

    public MassTransitAlertSink(
        IPublishEndpoint publisher,
        IAlertHistoryStore history,
        ILogger<MassTransitAlertSink> log)
    {
        _publisher = publisher;
        _history = history;
        _log = log;
    }

    public async Task AlertRaisedAsync(RaisedAlert alert, CancellationToken ct = default)
    {
        await _history.AppendRaisedAsync(alert, ct);

        if (alert.IsComposite)
        {
            var evt = AlertEventFactory.ToCompositeAlertTriggered(alert);
            await _publisher.Publish(evt, ct);

            _log.LogInformation(
                "CompositeAlertTriggered {RuleCode} ({Severity}) region {RegionId}: {Conditions}",
                alert.RuleCode,
                alert.Severity,
                alert.RegionId,
                string.Join(", ", evt.Conditions.Select(c => $"{c.Metric}={c.Value} {c.Comparator} {c.Threshold}")));

            return;
        }

        var single = AlertEventFactory.ToAlertTriggered(alert);
        await _publisher.Publish(single, ct);

        _log.LogInformation(
            "AlertTriggered {RuleCode} ({Severity}) region {RegionId}: {Metric}={Value}{Unit} (ngưỡng {Threshold})",
            alert.RuleCode,
            alert.Severity,
            alert.RegionId,
            single.Metric,
            single.Value,
            MetricCatalog.UnitOf(single.Metric),
            single.Threshold);
    }

    /// <summary>
    /// Chỉ ghi lịch sử + log. KHÔNG publish message vì contract chưa có <c>AlertResolved</c>
    /// — xem §9.1 của docs/alert-service-design.md. Phase 2 chỉ cần thêm một lệnh Publish ở đây.
    /// </summary>
    public async Task AlertResolvedAsync(ResolvedAlert alert, CancellationToken ct = default)
    {
        await _history.AppendResolvedAsync(alert, ct);

        _log.LogInformation(
            "Alert {RuleCode} tại region {RegionId} đã hết sau {Duration} (không publish: contract chưa có AlertResolved)",
            alert.RuleCode,
            alert.RegionId,
            alert.Duration);
    }
}
