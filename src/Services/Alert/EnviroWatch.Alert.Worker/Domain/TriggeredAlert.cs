namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Kết quả một luật kích hoạt tại một thời điểm — tương ứng phần tử trả về của
/// <c>evaluate()</c> trong prototype. Chưa biết đây là alert mới hay alert đang kéo dài;
/// việc đó do <see cref="AlertStateTracker"/> quyết.
/// </summary>
public sealed record TriggeredAlert(
    Guid RuleId,
    string RuleCode,
    string RuleName,
    string Severity,
    bool IsComposite,
    string Advice,
    IReadOnlyList<EvaluatedCondition> Conditions);
