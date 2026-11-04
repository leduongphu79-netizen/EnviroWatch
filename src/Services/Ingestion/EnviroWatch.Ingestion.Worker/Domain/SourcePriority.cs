using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Chọn MỘT giá trị cho mỗi metric — chép bảng <c>PREFERENCE</c> của <c>prototype/src/store.js</c>.
/// </summary>
/// <remarks>
/// Chỉ những nguồn đã THÀNH CÔNG trong chu kỳ mới có mặt trong đầu vào, nên "WAQI lỗi / trạm quá cũ"
/// tự động rơi xuống nguồn kế tiếp (aqi lấy từ Open-Meteo). Source của kết quả là nguồn thật.
/// Việc hiển thị "nguồn khác" (alternatives) của prototype bị bỏ trong bản thật.
/// </remarks>
public static class SourcePriority
{
    private static readonly string[] AqiOrder =
    [
        Sources.Scenario, Sources.Waqi, Sources.OpenMeteo, Sources.Simulated, Sources.SimulatedNoise,
        Sources.SimulatedFallback
    ];

    private static readonly string[] DefaultOrder =
    [
        Sources.Scenario, Sources.OpenMeteo, Sources.Simulated, Sources.SimulatedNoise, Sources.Waqi,
        Sources.SimulatedFallback
    ];

    /// <summary>Hạng của nguồn với metric (nhỏ = ưu tiên hơn). Nguồn lạ xếp cuối.</summary>
    public static int Rank(string metric, string source)
    {
        var order = metric == EnviroMetrics.Aqi ? AqiOrder : DefaultOrder;
        var i = Array.IndexOf(order, source);
        return i < 0 ? int.MaxValue : i;
    }

    /// <summary>
    /// Mỗi metric giữ đúng một số đo: nguồn có hạng nhỏ nhất; cùng hạng thì lấy cái xuất hiện trước.
    /// Kết quả theo thứ tự <see cref="MetricUnits.Ordered"/>.
    /// </summary>
    public static IReadOnlyList<RawMeasurement> PickOnePerMetric(IEnumerable<RawMeasurement> candidates) =>
        candidates
            .Select((m, index) => (m, index))
            .GroupBy(x => x.m.Metric, StringComparer.Ordinal)
            .Select(g => g.OrderBy(x => Rank(x.m.Metric, x.m.Source)).ThenBy(x => x.index).First().m)
            .OrderBy(m => MetricUnits.OrderOf(m.Metric))
            .ToList();
}
