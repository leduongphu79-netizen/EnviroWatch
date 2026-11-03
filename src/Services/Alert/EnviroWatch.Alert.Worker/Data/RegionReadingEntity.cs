namespace EnviroWatch.Alert.Worker.Data;

/// <summary>
/// Bảng <c>region_readings</c> — giá trị mới nhất của từng metric theo region.
/// Khóa chính kép (RegionId, Metric).
/// </summary>
public class RegionReadingEntity
{
    public Guid RegionId { get; set; }

    public string Metric { get; set; } = string.Empty;

    public double Value { get; set; }

    public DateTimeOffset RecordedAt { get; set; }
}
