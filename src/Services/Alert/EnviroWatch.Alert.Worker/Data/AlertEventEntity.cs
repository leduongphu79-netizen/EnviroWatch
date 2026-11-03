namespace EnviroWatch.Alert.Worker.Data;

/// <summary>Bảng <c>alert_events</c> — lịch sử raised / resolved.</summary>
public class AlertEventEntity
{
    public const string TypeRaised = "raised";
    public const string TypeResolved = "resolved";

    public long Id { get; set; }

    public Guid RegionId { get; set; }

    public Guid RuleId { get; set; }

    public string RuleCode { get; set; } = string.Empty;

    /// <summary><see cref="TypeRaised"/> hoặc <see cref="TypeResolved"/>.</summary>
    public string Type { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public bool IsComposite { get; set; }

    public string Advice { get; set; } = string.Empty;

    public string ConditionsJson { get; set; } = "[]";

    public DateTimeOffset Since { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}
