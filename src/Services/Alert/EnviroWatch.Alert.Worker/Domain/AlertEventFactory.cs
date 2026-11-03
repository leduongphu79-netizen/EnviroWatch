using EnviroWatch.Contracts.Events;

namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Chuyển <see cref="RaisedAlert"/> sang event của contract. Tách riêng khỏi MassTransit để
/// test được việc map field mà không cần broker (Bước 2), và để Bước 3 chỉ còn một lệnh publish.
/// </summary>
public static class AlertEventFactory
{
    /// <summary>Luật đơn: một metric, một ngưỡng.</summary>
    public static AlertTriggered ToAlertTriggered(RaisedAlert alert)
    {
        if (alert.IsComposite)
        {
            throw new InvalidOperationException(
                $"Luật '{alert.RuleCode}' là composite, phải dùng {nameof(ToCompositeAlertTriggered)}.");
        }

        if (alert.Conditions.Count != 1)
        {
            throw new InvalidOperationException(
                $"Luật đơn '{alert.RuleCode}' phải có đúng 1 điều kiện, đang có {alert.Conditions.Count}.");
        }

        var condition = alert.Conditions[0];

        return new AlertTriggered(
            RegionId: alert.RegionId,
            RuleId: alert.RuleId,
            Severity: alert.Severity,
            Metric: condition.Metric,
            Value: condition.Actual,
            Threshold: condition.Threshold,
            Timestamp: alert.Since);
    }

    /// <summary>Luật composite: nhiều điều kiện cùng lúc, kèm advice.</summary>
    public static CompositeAlertTriggered ToCompositeAlertTriggered(RaisedAlert alert)
    {
        if (!alert.IsComposite)
        {
            throw new InvalidOperationException(
                $"Luật '{alert.RuleCode}' là luật đơn, phải dùng {nameof(ToAlertTriggered)}.");
        }

        var conditions = new List<CompositeAlertCondition>(alert.Conditions.Count);

        foreach (var condition in alert.Conditions)
        {
            conditions.Add(new CompositeAlertCondition(
                condition.Metric,
                condition.Actual,
                condition.Threshold,
                condition.Op.ToSymbol()));
        }

        return new CompositeAlertTriggered(
            RegionId: alert.RegionId,
            RuleId: alert.RuleId,
            Severity: alert.Severity,
            Conditions: conditions,
            Advice: alert.Advice,
            Timestamp: alert.Since);
    }
}
