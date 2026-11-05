namespace EnviroWatch.Notification.Worker;

/// <summary>Section <c>Notification:Seed</c> — người đăng ký demo khi Identity chưa có (docs §2.3).</summary>
public sealed class SeedOptions
{
    public bool Enabled { get; set; } = true;

    public List<SeedSubscriptionOptions> Subscriptions { get; set; } = new();
}
