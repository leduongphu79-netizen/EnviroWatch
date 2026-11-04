using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Một nguồn dữ liệu môi trường (port từ hợp đồng adapter của prototype).
/// </summary>
/// <remarks>
/// Quy ước: adapter trả giá trị ở <b>đơn vị chuẩn</b> (<see cref="MetricUnits"/>), tự quy đổi nếu
/// nguồn dùng đơn vị khác (hoặc yêu cầu đúng đơn vị, như Open-Meteo <c>wind_speed_unit=kmh</c>). Lỗi thì ném — <see cref="RegionPoller"/> cô lập.
/// </remarks>
public interface IDataSourceAdapter
{
    string Name { get; }

    /// <param name="now">Thời điểm của lần poll (simulator dùng làm seed; WAQI dùng để đo độ cũ của trạm).</param>
    Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct);
}
