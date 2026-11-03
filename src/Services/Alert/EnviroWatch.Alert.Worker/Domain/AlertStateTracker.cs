namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Cài đặt của <c>AlertTracker.update()</c> trong prototype: so tập luật vừa kích hoạt với tập
/// alert đang active để quyết định raise / refresh / resolve.
/// </summary>
/// <remarks>
/// Ba hành vi phải giữ đúng như prototype:
/// <list type="bullet">
/// <item>Alert đang kéo dài chỉ phát MỘT lần raise, các lần sau chỉ refresh giá trị.</item>
/// <item>Luật không còn thỏa thì alert được resolve và xóa khỏi store.</item>
/// <item>Đã resolve thì raise lại được khi điều kiện tái xuất hiện.</item>
/// </list>
/// </remarks>
public sealed class AlertStateTracker
{
    private readonly IActiveAlertStore _store;

    public AlertStateTracker(IActiveAlertStore store) => _store = store;

    public async Task<AlertStateChange> UpdateAsync(
        Guid regionId,
        IReadOnlyList<TriggeredAlert> triggered,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var active = await _store.GetActiveAsync(regionId, ct);
        var activeByCode = new Dictionary<string, ActiveAlert>(StringComparer.Ordinal);

        foreach (var alert in active)
        {
            activeByCode[alert.RuleCode] = alert;
        }

        var raised = new List<RaisedAlert>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var hit in triggered)
        {
            seen.Add(hit.RuleCode);

            if (activeByCode.TryGetValue(hit.RuleCode, out var existing))
            {
                // Alert đang kéo dài: chỉ cập nhật giá trị, KHÔNG phát event mới.
                existing.Refresh(hit, now);
                await _store.RefreshAsync(existing, ct);
                continue;
            }

            var created = new ActiveAlert(regionId, hit, now);

            // TryAddAsync trả về false khi có consumer khác vừa thêm đúng alert này
            // (ràng buộc UNIQUE ở bản EF) — khi đó coi như đang active, không raise lần hai.
            if (await _store.TryAddAsync(created, ct))
            {
                raised.Add(RaisedAlert.From(created));
            }
        }

        var resolved = new List<ResolvedAlert>();

        foreach (var alert in active)
        {
            if (seen.Contains(alert.RuleCode))
            {
                continue;
            }

            await _store.RemoveAsync(regionId, alert.RuleCode, ct);
            resolved.Add(ResolvedAlert.From(alert, now));
        }

        return new AlertStateChange(raised, resolved);
    }
}
