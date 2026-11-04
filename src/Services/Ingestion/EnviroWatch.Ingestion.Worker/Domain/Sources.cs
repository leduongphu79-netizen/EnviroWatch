namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>Giá trị của <c>MeasurementRecorded.Source</c> — giữ đúng chuỗi của prototype.</summary>
public static class Sources
{
    public const string OpenMeteo = "open-meteo";
    public const string Waqi = "waqi";
    public const string Simulated = "simulated";
    public const string SimulatedNoise = "simulated-noise";
    public const string SimulatedFallback = "simulated-fallback";
    public const string Scenario = "scenario";
}
