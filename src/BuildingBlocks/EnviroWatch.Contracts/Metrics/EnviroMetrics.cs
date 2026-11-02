namespace EnviroWatch.Contracts.Metrics;

public static class EnviroMetrics
{
    public const string Aqi = "aqi";
    public const string Pm25 = "pm25";
    public const string Pm10 = "pm10";
    public const string Co = "co";
    public const string No2 = "no2";
    public const string So2 = "so2";
    public const string O3 = "o3";
    public const string Temperature = "temperature";
    public const string Humidity = "humidity";
    public const string Uv = "uv";
    public const string Rainfall = "rainfall";
    public const string Wind = "wind";
    public const string Noise = "noise";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Aqi, Pm25, Pm10, Co, No2, So2, O3,
        Temperature, Humidity, Uv, Rainfall, Wind, Noise
    };
}
