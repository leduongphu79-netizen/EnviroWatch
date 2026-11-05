namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Hai mức độ mà Alert Service phát ra (giữ đúng chuỗi của prototype). Thứ tự: warning &lt; critical.
/// </summary>
public static class AlertSeverity
{
    public const string Warning = "warning";
    public const string Critical = "critical";

    /// <summary>So khớp chính xác (phân biệt hoa/thường), không trim — dữ liệu lệch là dữ liệu rác.</summary>
    public static bool IsKnown(string? severity) => severity is Warning or Critical;

    public static int Rank(string severity) => severity switch
    {
        Warning => 1,
        Critical => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), "Severity không hợp lệ.")
    };

    /// <summary>Nhãn hiển thị trong email: <c>WARNING</c> / <c>CRITICAL</c>.</summary>
    public static string Label(string severity) => severity == Critical ? "CRITICAL" : "WARNING";

    public static string Title(string severity) => severity == Critical ? "Critical" : "Warning";
}
