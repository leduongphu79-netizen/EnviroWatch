namespace EnviroWatch.Notification.Worker;

/// <summary>Một dòng seed. <see cref="Region"/> là slug của RegionCatalog; <see cref="Rules"/> là mã luật (null = mọi luật).</summary>
public sealed class SeedSubscriptionOptions
{
    public Guid UserId { get; set; }

    public string Email { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Region { get; set; } = string.Empty;

    public string MinSeverity { get; set; } = "warning";

    public List<string>? Rules { get; set; }

    public bool Enabled { get; set; } = true;
}
