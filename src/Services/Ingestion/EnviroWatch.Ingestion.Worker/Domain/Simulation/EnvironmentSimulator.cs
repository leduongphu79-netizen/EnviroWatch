using System.Globalization;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Ingestion.Worker.Domain.Simulation;

/// <summary>
/// Simulator đầy đủ 13 metric — port <c>SimulatedAdapter.fetch</c> + <c>derivePollutants</c> của
/// <c>prototype/src/adapters/simulated.js</c>. Công cụ dev/demo, KHÔNG phải dữ liệu thật.
/// </summary>
/// <remarks>
/// Tất định: cùng region (slug) + cùng phút → cùng kết quả. Giữ quirk của prototype: giờ địa phương
/// luôn tính theo UTC+7 cho mọi region. Thứ tự gọi <c>rnd()</c> phải giữ y hệt prototype, kể cả lần
/// gọi cho hướng gió (không publish) — nếu bỏ thì giá trị noise phía sau sẽ lệch.
/// </remarks>
public static class EnvironmentSimulator
{
    /// <summary>PM2.5 nền (µg/m³) theo slug — trung bình dài hạn ước lượng.</summary>
    private static readonly Dictionary<string, double> BasePm25 = new(StringComparer.Ordinal)
    {
        // Vietnam
        ["hanoi"] = 38, ["hcmc"] = 22, ["haiphong"] = 28, ["danang"] = 12, ["hue"] = 10, ["nhatrang"] = 8,
        ["dalat"] = 7, ["cantho"] = 18, ["halong"] = 20, ["vungtau"] = 11, ["quynhon"] = 10, ["bmt"] = 9,
        ["vinh"] = 24,
        // SE Asia + nearby
        ["bangkok"] = 26, ["jakarta"] = 32, ["manila"] = 20, ["kl"] = 15, ["sg"] = 11, ["pp"] = 24,
        ["yangon"] = 30, ["hk"] = 17, ["taipei"] = 14, ["tokyo"] = 10, ["seoul"] = 24, ["beijing"] = 55,
        ["delhi"] = 95, ["lahore"] = 110, ["dhaka"] = 85,
    };

    private const double DefaultPm25 = 20;

    private static double Clamp(double v, double lo, double hi) => Math.Min(hi, Math.Max(lo, v));

    /// <summary>Sinh đủ 13 metric theo thứ tự <see cref="MetricUnits.Ordered"/>, đã làm tròn decimals+1.</summary>
    public static IReadOnlyList<RawMeasurement> Generate(Region region, DateTimeOffset now, string source)
    {
        var values = GenerateValues(region.Slug, now);
        return MetricUnits.Ordered
            .Select(metric => new RawMeasurement(metric,
                JsMath.Round(values[metric], MetricUnits.DecimalsOf(metric) + 1), source))
            .ToList();
    }

    private static Dictionary<string, double> GenerateValues(string slug, DateTimeOffset now)
    {
        var unixMs = now.ToUnixTimeMilliseconds();
        var local = DateTimeOffset.FromUnixTimeMilliseconds(unixMs + 7 * 3_600_000L).UtcDateTime; // UTC+7
        var h = local.Hour + local.Minute / 60.0;
        var minute = (long)Math.Floor(unixMs / 60000.0);
        var rnd = DeterministicRandom.Mulberry32(
            DeterministicRandom.Hash(slug + ":" + minute.ToString(CultureInfo.InvariantCulture)));

        var rush = Math.Exp(-((h - 8) * (h - 8)) / 4) + Math.Exp(-((h - 18) * (h - 18)) / 4); // đỉnh sáng + chiều
        var basePm25 = BasePm25.GetValueOrDefault(slug, DefaultPm25);
        var pm25 = JsMath.Round(basePm25 * (0.8 + 0.5 * rush) * (1 + (rnd() - 0.5) * 0.12), 1);

        // derivePollutants: thứ tự gọi rnd() = pm10, co, no2, so2
        double J() => 1 + (rnd() - 0.5) * 0.1;
        var pm10 = pm25 * 1.5 * J();
        var co = (250 + pm25 * 9) * J();
        var no2 = (8 + pm25 * 0.55) * J();
        var so2 = (2 + pm25 * 0.12) * J();
        var aqi = AqiCalculator.Pm25ToAqi(pm25);

        var temperature = 28 + 4.5 * Math.Sin((h - 9) / 24 * 2 * Math.PI) + (rnd() - 0.5);
        var humidity = Clamp(78 - (temperature - 24) * 3.2 + (rnd() - 0.5) * 3, 35, 98);
        var sun = Math.Max(0, Math.Sin((h - 6) / 12 * Math.PI));
        var uv = h >= 6 && h <= 18 ? 11 * sun * (0.9 + 0.1 * rnd()) : 0; // rnd() chỉ gọi trong khung giờ
        var o3 = 12 + 60 * sun + rnd() * 4;
        var wind = Math.Max(1, 8 + 4 * Math.Sin(h / 24 * 2 * Math.PI) + rnd() * 3);
        _ = rnd(); // hướng gió của prototype (không phải metric) — vẫn phải tiêu thụ để giữ chuỗi ngẫu nhiên
        var noise = 46 + 18 * Clamp(Math.Sin((h - 5) / 17 * Math.PI), 0, 1) + 6 * rush + (rnd() - 0.5) * 4;

        return new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [EnviroMetrics.Aqi] = aqi,
            [EnviroMetrics.Pm25] = pm25,
            [EnviroMetrics.Pm10] = pm10,
            [EnviroMetrics.Co] = co,
            [EnviroMetrics.No2] = no2,
            [EnviroMetrics.So2] = so2,
            [EnviroMetrics.O3] = o3,
            [EnviroMetrics.Temperature] = temperature,
            [EnviroMetrics.Humidity] = humidity,
            [EnviroMetrics.Uv] = uv,
            [EnviroMetrics.Rainfall] = 0,
            [EnviroMetrics.Wind] = wind,
            [EnviroMetrics.Noise] = noise,
        };
    }
}
