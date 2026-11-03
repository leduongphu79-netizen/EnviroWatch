using EnviroWatch.Alert.Worker.Domain;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Test double của <see cref="IAlertSink"/> — tương đương callback <c>onRaised</c> mà
/// <c>prototype.test.js</c> dùng để đếm số lần phát cảnh báo.
/// </summary>
public sealed class RecordingAlertSink : IAlertSink
{
    public List<RaisedAlert> Raised { get; } = [];

    public List<ResolvedAlert> Resolved { get; } = [];

    public Task AlertRaisedAsync(RaisedAlert alert, CancellationToken ct = default)
    {
        Raised.Add(alert);
        return Task.CompletedTask;
    }

    public Task AlertResolvedAsync(ResolvedAlert alert, CancellationToken ct = default)
    {
        Resolved.Add(alert);
        return Task.CompletedTask;
    }
}
