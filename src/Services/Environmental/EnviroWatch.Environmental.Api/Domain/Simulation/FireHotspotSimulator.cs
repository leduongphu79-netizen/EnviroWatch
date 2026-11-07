using System.Globalization;

namespace EnviroWatch.Environmental.Api.Domain.Simulation;

/// <summary>
/// Điểm cháy MÔ PHỎNG kiểu NASA FIRMS — port <c>activeFires()</c> của <c>prototype/src/fires.js</c>.
/// Hệ thống thật sẽ cần event riêng + adapter FIRMS (cần MAP_KEY) ở Phase 2 (design §6.1 (ii)).
/// </summary>
public static class FireHotspotSimulator
{
    private const long MillisecondsPerDay = 86_400_000;

    private sealed record HotZone(string Id, double Lat, double Lon, double Radius, int Count, int Brightness);

    // Thứ tự vùng quyết định thứ tự điểm trong kết quả — giữ đúng như prototype.
    private static readonly HotZone[] Zones =
    [
        new("sumatra", -0.5, 102.0, 3.0, 14, 345),
        new("kalimantan", -1.5, 113.5, 3.5, 18, 360),
        new("myanmar", 21.0, 96.0, 2.5, 10, 335),
        new("nlaos", 19.5, 102.5, 2.0, 8, 325),
        new("ncambodia", 13.2, 104.5, 1.5, 6, 320),
        new("cvietnam", 14.5, 108.0, 1.2, 4, 315),
        new("npakistan", 29.5, 73.0, 2.0, 7, 340),
        new("ngindia", 26.0, 82.0, 2.5, 10, 335),
    ];

    public static FireReport For(DateTimeOffset now)
    {
        // Gieo lại theo ngày để các điểm ổn định suốt buổi demo nhưng đổi qua ngày.
        var dayKey = FloorDiv(now.ToUnixTimeMilliseconds(), MillisecondsPerDay);
        var hotspots = new List<FireHotspot>();

        foreach (var z in Zones)
        {
            var rnd = DeterministicRandom.Mulberry32(
                DeterministicRandom.Hash(z.Id + ":" + dayKey.ToString(CultureInfo.InvariantCulture)));

            for (var i = 0; i < z.Count; i++)
            {
                // Thứ tự gọi rnd() phải đúng prototype: lat, lon, brightness, frp.
                var lat = z.Lat + (rnd() - 0.5) * 2 * z.Radius;
                var lon = z.Lon + (rnd() - 0.5) * 2 * z.Radius;
                var brightness = (int)DeterministicRandom.JsRound(z.Brightness + (rnd() - 0.5) * 40);
                var frp = (int)DeterministicRandom.JsRound(10 + rnd() * 90);
                hotspots.Add(new FireHotspot($"{z.Id}-{i}", lat, lon, brightness, frp, z.Id));
            }
        }

        var day = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(dayKey * MillisecondsPerDay).UtcDateTime);
        return new FireReport(day, hotspots);
    }

    private static long FloorDiv(long a, long b) => a / b - (a % b < 0 ? 1 : 0);
}
