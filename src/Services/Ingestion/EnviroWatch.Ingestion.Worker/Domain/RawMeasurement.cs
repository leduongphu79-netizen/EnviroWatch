namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Một số đo do adapter trả về, ĐÃ ở đơn vị chuẩn của <see cref="MetricUnits"/>.
/// <see cref="Source"/> luôn là nguồn thật đã sinh ra giá trị (xem <see cref="Sources"/>).
/// </summary>
public sealed record RawMeasurement(string Metric, double Value, string Source);
