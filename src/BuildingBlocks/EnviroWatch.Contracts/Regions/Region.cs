namespace EnviroWatch.Contracts.Regions;

/// <summary>
/// Một thành phố được giám sát. Bất biến: mọi thuộc tính là init-only.
/// </summary>
/// <param name="Id">Khóa dùng trên bus và trong mọi database (<c>RegionId</c> của các event).</param>
/// <param name="Slug">Khóa dễ đọc, dùng trên URL dashboard/map (<c>?region=hcmc</c>) và trong log.</param>
/// <param name="Name">Tên hiển thị (email, dashboard).</param>
/// <param name="Country">Nhãn quốc gia ngắn, dùng cho popup / bảng xếp hạng.</param>
/// <param name="Latitude">Vĩ độ — dùng cho Open-Meteo và tra cứu geo của WAQI.</param>
/// <param name="Longitude">Kinh độ.</param>
public sealed record Region(
    Guid Id,
    string Slug,
    string Name,
    string Country,
    double Latitude,
    double Longitude);
