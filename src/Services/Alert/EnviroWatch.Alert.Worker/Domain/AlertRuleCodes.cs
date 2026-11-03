namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Mã luật dạng chuỗi, giữ nguyên <c>rule.id</c> của <c>prototype/src/alerts.js</c>.
/// Dùng làm khóa chống báo trùng, khóa tra DB và nhãn log.
/// </summary>
public static class AlertRuleCodes
{
    // ---- luật đơn (7) ----
    public const string AqiUnhealthy = "aqi-unhealthy";
    public const string AqiVeryUnhealthy = "aqi-very-unhealthy";
    public const string UvVeryHigh = "uv-very-high";
    public const string ExtremeHeat = "extreme-heat";
    public const string HarmfulNoise = "harmful-noise";
    public const string StrongWind = "strong-wind";
    public const string HeavyRain = "heavy-rain";

    // ---- luật composite (4) ----
    public const string RespiratoryRisk = "respiratory-risk";
    public const string HeatStress = "heat-stress";
    public const string SunAndHeat = "sun-and-heat";
    public const string Storm = "storm";
}
