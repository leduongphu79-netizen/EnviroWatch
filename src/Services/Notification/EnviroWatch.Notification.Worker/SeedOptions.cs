namespace EnviroWatch.Notification.Worker;

/// <summary>Section <c>Notification:Seed</c> — người đăng ký demo, chỉ bật khi cần trình diễn mà không có Identity (docs §2.3).</summary>
public sealed class SeedOptions
{
    public bool Enabled { get; set; }

    public List<SeedSubscriptionOptions> Subscriptions { get; set; } = new();
}
