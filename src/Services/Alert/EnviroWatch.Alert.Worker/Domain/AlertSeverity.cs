namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Mức độ nghiêm trọng. Giữ đúng hai chuỗi của prototype: <c>warning</c> và <c>critical</c>.
/// </summary>
public static class AlertSeverity
{
    public const string Warning = "warning";
    public const string Critical = "critical";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { Warning, Critical };
}
