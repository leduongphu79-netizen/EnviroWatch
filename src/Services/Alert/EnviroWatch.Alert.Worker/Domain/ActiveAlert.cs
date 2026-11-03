namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Một alert đang kéo dài của một region — tương ứng phần tử trong <c>AlertTracker.active</c>
/// của prototype. Khóa định danh là cặp (<see cref="RegionId"/>, <see cref="RuleCode"/>).
/// </summary>
public sealed class ActiveAlert
{
    public ActiveAlert(Guid regionId, TriggeredAlert triggered, DateTimeOffset since)
    {
        RegionId = regionId;
        RuleId = triggered.RuleId;
        RuleCode = triggered.RuleCode;
        RuleName = triggered.RuleName;
        Severity = triggered.Severity;
        IsComposite = triggered.IsComposite;
        Advice = triggered.Advice;
        Conditions = triggered.Conditions;
        Since = since;
        LastSeen = since;
    }

    public Guid RegionId { get; }

    public Guid RuleId { get; }

    public string RuleCode { get; }

    public string RuleName { get; }

    public string Severity { get; }

    public bool IsComposite { get; }

    public string Advice { get; }

    /// <summary>Giá trị đo mới nhất của các điều kiện; được refresh mỗi lần luật còn thỏa.</summary>
    public IReadOnlyList<EvaluatedCondition> Conditions { get; set; }

    /// <summary>Thời điểm raise lần đầu — KHÔNG đổi suốt thời gian alert còn active.</summary>
    public DateTimeOffset Since { get; }

    /// <summary>Lần gần nhất điều kiện vẫn còn thỏa.</summary>
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>Cập nhật giá trị thực tế mà không phát event mới (prototype: nhánh <c>if (existing)</c>).</summary>
    public void Refresh(TriggeredAlert triggered, DateTimeOffset now)
    {
        Conditions = triggered.Conditions;
        LastSeen = now;
    }
}
