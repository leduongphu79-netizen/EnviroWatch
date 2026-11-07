namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Nhãn nguồn chuẩn của dải phân loại, trả ra trong <c>/api/v1/metrics</c>.</summary>
public static class MetricStandards
{
    public const string UsEpa = "us-epa";
    public const string UsEpa2024 = "us-epa-2024";

    /// <summary>
    /// European AQI theo giờ, bản prototype dùng. TODO trước khi nộp: đối chiếu bản EEA hiện hành
    /// (design §5.2, §13.1) — có thể EEA đã đổi dải sau hướng dẫn WHO 2021.
    /// </summary>
    public const string EeaHourly = "eea-hourly";

    public const string WhoUv = "who-uv";
    public const string Illustrative = "illustrative";
}
