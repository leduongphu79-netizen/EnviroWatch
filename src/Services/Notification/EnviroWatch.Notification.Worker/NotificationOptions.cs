using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.Notification.Worker;

/// <summary>Section <c>Notification</c> (docs/notification-service-design.md §9.1).</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notification";

    /// <summary>Cooldown email theo (người nhận, luật, vùng). <c>00:00:00</c> = tắt.</summary>
    public TimeSpan EmailCooldown { get; set; } = TimeSpan.FromHours(1);

    public DeliveryOptions Delivery { get; set; } = new();

    public RetrySweepOptions RetrySweep { get; set; } = new();

    public SeedOptions Seed { get; set; } = new();

    public RecipientOptions Recipients { get; set; } = new();

    public ClaimPolicy ToClaimPolicy() => new(Delivery.MaxAttempts, Delivery.MaxAge, Delivery.ClaimLease);
}
