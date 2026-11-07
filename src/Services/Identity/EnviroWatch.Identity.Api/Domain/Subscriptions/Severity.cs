namespace EnviroWatch.Identity.Api.Domain.Subscriptions;

/// <summary>Hai mức độ của Alert, thứ tự <c>warning &lt; critical</c> (như <c>AlertSeverity</c> của Notification).</summary>
public static class Severity
{
    public const string Warning = "warning";
    public const string Critical = "critical";

    /// <summary>Phân biệt hoa thường, như CHECK của cột.</summary>
    public static bool IsValid(string? value) => value is Warning or Critical;

    public static int Rank(string value) => value == Critical ? 2 : 1;
}
