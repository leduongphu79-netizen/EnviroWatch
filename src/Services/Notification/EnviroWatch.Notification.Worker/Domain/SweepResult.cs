namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Kết quả một lượt quét của sweeper.</summary>
public sealed record SweepResult(int Abandoned, int Claimed, DispatchResult Dispatch);
