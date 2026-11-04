namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>Khoảng cách mặt cầu (haversine). Đủ chính xác (~0,5 %) cho việc lọc trạm theo bán kính.</summary>
public static class GeoDistance
{
    /// <summary>Bán kính trung bình của Trái Đất (IUGG), km.</summary>
    public const double EarthRadiusKm = 6371.0088;

    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double deg) => deg * Math.PI / 180;

        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
