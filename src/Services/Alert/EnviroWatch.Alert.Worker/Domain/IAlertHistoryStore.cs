namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Lịch sử raised / resolved — tương đương mảng <c>AlertTracker.events</c> của prototype,
/// nhưng lưu bền vào bảng <c>alert_events</c> và không giới hạn 200 dòng.
/// </summary>
public interface IAlertHistoryStore
{
    Task AppendRaisedAsync(RaisedAlert alert, CancellationToken ct = default);

    Task AppendResolvedAsync(ResolvedAlert alert, CancellationToken ct = default);
}
