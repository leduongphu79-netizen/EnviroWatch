namespace EnviroWatch.Alert.Worker.Domain.InMemory;

/// <summary>
/// Bỏ qua việc ghi lịch sử. Dùng cho integration test khi không muốn phụ thuộc Postgres.
/// </summary>
public sealed class NullAlertHistoryStore : IAlertHistoryStore
{
    public Task AppendRaisedAsync(RaisedAlert alert, CancellationToken ct = default) => Task.CompletedTask;

    public Task AppendResolvedAsync(ResolvedAlert alert, CancellationToken ct = default) => Task.CompletedTask;
}
