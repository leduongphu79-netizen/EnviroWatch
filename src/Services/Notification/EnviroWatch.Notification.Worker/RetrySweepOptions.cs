namespace EnviroWatch.Notification.Worker;

/// <summary>Section <c>Notification:RetrySweep</c>.</summary>
public sealed class RetrySweepOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Chu kỳ quét, đồng thời là thời gian một delivery phải nằm yên trước khi sweeper đụng tới.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    public int BatchSize { get; set; } = 50;
}
