namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>Kết quả một lần gọi một adapter (hoặc bước fallback / scenario) cho một region.</summary>
/// <param name="Adapter">Tên adapter, hoặc <c>fallback</c> / <c>scenario</c>.</param>
/// <param name="Ok">Thành công hay không.</param>
/// <param name="Elapsed">Thời gian chạy.</param>
/// <param name="Count">Số metric hợp lệ nhận được (hoặc số metric được lấp/ghi đè).</param>
/// <param name="Error">Message lỗi (đã an toàn để log — không chứa token).</param>
/// <param name="Metrics">Với fallback: metric được lấp. Với scenario: metric bị ghi đè.</param>
public sealed record AdapterStatus(
    string Adapter,
    bool Ok,
    TimeSpan Elapsed,
    int Count,
    string? Error = null,
    IReadOnlyList<string>? Metrics = null);

/// <param name="Selected">Mỗi metric đúng một số đo, theo thứ tự <see cref="MetricUnits.Ordered"/>.</param>
/// <param name="Statuses">Trạng thái từng adapter, theo thứ tự đã chạy.</param>
/// <param name="Rejected">Số đo bị loại vì ngoài khoảng hợp lệ (<see cref="MetricRanges"/>) — để log cảnh báo.</param>
public sealed record PollResult(
    IReadOnlyList<RawMeasurement> Selected,
    IReadOnlyList<AdapterStatus> Statuses,
    IReadOnlyList<RawMeasurement> Rejected)
{
    public int AdapterFailures => Statuses.Count(s => !s.Ok);

    public int FallbackFilled =>
        Statuses.Where(s => s.Adapter == RegionPoller.FallbackStatusName).Sum(s => s.Count);
}
