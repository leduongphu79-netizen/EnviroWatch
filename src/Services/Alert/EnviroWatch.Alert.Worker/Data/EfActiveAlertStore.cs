using EnviroWatch.Alert.Worker.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Alert.Worker.Data;

/// <summary>
/// Bản Postgres của <see cref="IActiveAlertStore"/>. Trạng thái bền vững để restart container
/// không phát lại toàn bộ alert cũ.
/// </summary>
public sealed class EfActiveAlertStore : IActiveAlertStore
{
    private readonly AlertDbContext _db;
    private readonly ILogger<EfActiveAlertStore> _log;

    public EfActiveAlertStore(AlertDbContext db, ILogger<EfActiveAlertStore> log)
    {
        _db = db;
        _log = log;
    }

    public async Task<IReadOnlyList<ActiveAlert>> GetActiveAsync(Guid regionId, CancellationToken ct = default)
    {
        var rows = await _db.ActiveAlerts
            .Where(a => a.RegionId == regionId)
            .AsNoTracking()
            .ToListAsync(ct);

        var result = new List<ActiveAlert>(rows.Count);

        foreach (var row in rows)
        {
            result.Add(ToDomain(row));
        }

        return result;
    }

    public async Task<bool> TryAddAsync(ActiveAlert alert, CancellationToken ct = default)
    {
        _db.ActiveAlerts.Add(new ActiveAlertEntity
        {
            Id = Guid.NewGuid(),
            RegionId = alert.RegionId,
            RuleId = alert.RuleId,
            RuleCode = alert.RuleCode,
            RuleName = alert.RuleName,
            Severity = alert.Severity,
            IsComposite = alert.IsComposite,
            Advice = alert.Advice,
            ConditionsJson = ConditionsJson.Serialize(alert.Conditions),
            Since = alert.Since,
            LastSeen = alert.LastSeen
        });

        try
        {
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            // Vi phạm UNIQUE(region_id, rule_code): một consumer khác vừa thêm đúng alert này.
            // Coi như đang active => KHÔNG raise lần hai.
            _db.ChangeTracker.Clear();
            _log.LogDebug(
                ex,
                "Alert {RuleCode} của region {RegionId} đã được tiến trình khác thêm trước, bỏ qua raise trùng.",
                alert.RuleCode,
                alert.RegionId);

            return false;
        }
    }

    public async Task RefreshAsync(ActiveAlert alert, CancellationToken ct = default)
    {
        var row = await _db.ActiveAlerts
            .FirstOrDefaultAsync(a => a.RegionId == alert.RegionId && a.RuleCode == alert.RuleCode, ct);

        if (row is null)
        {
            return;
        }

        row.ConditionsJson = ConditionsJson.Serialize(alert.Conditions);
        row.LastSeen = alert.LastSeen;

        await _db.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(Guid regionId, string ruleCode, CancellationToken ct = default)
    {
        await _db.ActiveAlerts
            .Where(a => a.RegionId == regionId && a.RuleCode == ruleCode)
            .ExecuteDeleteAsync(ct);
    }

    private static ActiveAlert ToDomain(ActiveAlertEntity row)
    {
        var triggered = new TriggeredAlert(
            row.RuleId,
            row.RuleCode,
            row.RuleName,
            row.Severity,
            row.IsComposite,
            row.Advice,
            ConditionsJson.Deserialize(row.ConditionsJson));

        return new ActiveAlert(row.RegionId, triggered, row.Since)
        {
            LastSeen = row.LastSeen
        };
    }
}
