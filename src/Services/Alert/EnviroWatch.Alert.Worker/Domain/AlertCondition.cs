namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Một điều kiện của luật: "metric op threshold" (ví dụ <c>aqi &gt;= 151</c>).
/// </summary>
public sealed record AlertCondition(string Metric, Comparator Op, double Threshold)
{
    /// <summary>
    /// Điều kiện có thỏa với giá trị đo <paramref name="actual"/> hay không.
    /// NaN / Infinity luôn coi là KHÔNG thỏa (prototype: <c>typeof actual === 'number'</c>).
    /// </summary>
    public bool IsMet(double actual) => double.IsFinite(actual) && Op.Holds(actual, Threshold);
}
