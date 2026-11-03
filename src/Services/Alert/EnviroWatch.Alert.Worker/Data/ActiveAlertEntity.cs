namespace EnviroWatch.Alert.Worker.Data;

/// <summary>Bảng <c>active_alerts</c> — alert đang kéo dài. UNIQUE(region_id, rule_code) chống báo trùng.</summary>
public class ActiveAlertEntity
{
    public Guid Id { get; set; }

    public Guid RegionId { get; set; }

    public Guid RuleId { get; set; }

    public string RuleCode { get; set; } = string.Empty;

    public string RuleName { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public bool IsComposite { get; set; }

    public string Advice { get; set; } = string.Empty;

    /// <summary>JSON của danh sách điều kiện kèm giá trị thực tế (cột jsonb).</summary>
    public string ConditionsJson { get; set; } = "[]";

    public DateTimeOffset Since { get; set; }

    public DateTimeOffset LastSeen { get; set; }
}
