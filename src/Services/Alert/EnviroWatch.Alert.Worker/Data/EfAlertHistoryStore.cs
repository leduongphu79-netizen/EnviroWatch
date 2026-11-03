using EnviroWatch.Alert.Worker.Domain;

namespace EnviroWatch.Alert.Worker.Data;

/// <summary>Ghi lịch sử raised / resolved vào bảng <c>alert_events</c>.</summary>
public sealed class EfAlertHistoryStore : IAlertHistoryStore
{
    private readonly AlertDbContext _db;

    public EfAlertHistoryStore(AlertDbContext db) => _db = db;

    public async Task AppendRaisedAsync(RaisedAlert alert, CancellationToken ct = default)
    {
        _db.AlertEvents.Add(new AlertEventEntity
        {
            RegionId = alert.RegionId,
            RuleId = alert.RuleId,
            RuleCode = alert.RuleCode,
            Type = AlertEventEntity.TypeRaised,
            Severity = alert.Severity,
            IsComposite = alert.IsComposite,
            Advice = alert.Advice,
            ConditionsJson = ConditionsJson.Serialize(alert.Conditions),
            Since = alert.Since,
            OccurredAt = alert.Since
        });

        await _db.SaveChangesAsync(ct);
    }

    public async Task AppendResolvedAsync(ResolvedAlert alert, CancellationToken ct = default)
    {
        _db.AlertEvents.Add(new AlertEventEntity
        {
            RegionId = alert.RegionId,
            RuleId = alert.RuleId,
            RuleCode = alert.RuleCode,
            Type = AlertEventEntity.TypeResolved,
            Severity = alert.Severity,
            IsComposite = alert.IsComposite,
            Advice = alert.Advice,
            ConditionsJson = ConditionsJson.Serialize(alert.Conditions),
            Since = alert.Since,
            OccurredAt = alert.ResolvedAt
        });

        await _db.SaveChangesAsync(ct);
    }
}
