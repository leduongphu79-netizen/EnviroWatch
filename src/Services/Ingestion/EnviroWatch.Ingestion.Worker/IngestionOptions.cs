using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Ingestion.Worker;

public enum IngestionMode
{
    /// <summary>Mọi metric từ simulator (mặc định — không phụ thuộc mạng).</summary>
    Simulated,

    /// <summary>Open-Meteo + WAQI (nếu có token) + simulated-noise; thiếu thì fallback simulator.</summary>
    Live,
}

/// <summary>Section <c>Ingestion</c> trong appsettings / biến môi trường <c>Ingestion__*</c>.</summary>
public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    public IngestionMode Mode { get; set; } = IngestionMode.Simulated;

    /// <summary>Chu kỳ poll. Phải ≈ ½ <c>Alert:ReadingTtl</c> (30 phút) để luật composite không chập chờn.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Chờ trước chu kỳ ĐẦU TIÊN (compose đặt 30 giây, mã mặc định 0). Lý do: RabbitMQ bỏ âm thầm message không có binding,
    /// nên nếu Ingestion nối bus trước Alert / Environmental thì cả chu kỳ đầu mất ở lần triển khai đầu (docs/system-test-plan.md H2).
    /// </summary>
    public TimeSpan InitialDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Số region poll song song.</summary>
    public int MaxConcurrency { get; set; } = 4;

    /// <summary>Timeout mỗi request HTTP tới nguồn ngoài.</summary>
    public TimeSpan HttpTimeout { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>Chỉ có tác dụng ở Live: metric thiếu được lấp bằng simulator (source <c>simulated-fallback</c>).</summary>
    public bool FallbackEnabled { get; set; } = true;

    public OpenMeteoOptions OpenMeteo { get; set; } = new();

    public WaqiOptions Waqi { get; set; } = new();

    public ScenarioOptions Scenario { get; set; } = new();

    /// <summary>Scenario đã validate, hoặc null nếu không cấu hình.</summary>
    public ScenarioOverride? BuildScenario() =>
        string.IsNullOrWhiteSpace(Scenario.Region) || Scenario.Values.Count == 0
            ? null
            : new ScenarioOverride(Scenario.Region.Trim(),
                new Dictionary<string, double>(Scenario.Values, StringComparer.Ordinal));
}

public sealed class OpenMeteoOptions
{
    public string WeatherUrl { get; set; } = "https://api.open-meteo.com/v1/forecast";

    public string AirQualityUrl { get; set; } = "https://air-quality-api.open-meteo.com/v1/air-quality";
}

public sealed class WaqiOptions
{
    public string BaseUrl { get; set; } = "https://api.waqi.info";

    /// <summary>Token WAQI (bí mật). Rỗng → không đăng ký adapter WAQI. KHÔNG BAO GIỜ log giá trị này.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>Dữ liệu trạm cũ hơn mốc này bị coi là lỗi (để Open-Meteo/fallback thay thế).</summary>
    public TimeSpan MaxStationAge { get; set; } = TimeSpan.FromHours(3);

    /// <summary>
    /// Trạm WAQI xa tọa độ region hơn mốc này (haversine, km), hoặc thiếu <c>city.geo</c>, bị coi là lỗi nguồn.
    /// Lý do: <c>feed/geo:</c> trả trạm gần nhất CÒN số liệu — có thể ở nước khác (HCMC → Ubon Ratchathani).
    /// </summary>
    public double MaxStationDistanceKm { get; set; } = 50;

    public bool HasToken => !string.IsNullOrWhiteSpace(Token);
}

public sealed class ScenarioOptions
{
    /// <summary>Slug region trong RegionCatalog, ví dụ <c>hanoi</c>. Rỗng → tắt scenario.</summary>
    public string? Region { get; set; }

    /// <summary>metric → giá trị cố định, ví dụ <c>{ "aqi": 162, "humidity": 92 }</c>.</summary>
    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Validate lúc khởi động (fail fast) — cấu hình sai thì container chết ngay, không chạy âm thầm.</summary>
public sealed class IngestionOptionsValidator : IValidateOptions<IngestionOptions>
{
    /// <summary>Trần để một giá trị gõ nhầm không làm worker im lặng hàng ngày trời trước chu kỳ đầu.</summary>
    public static readonly TimeSpan MaxInitialDelay = TimeSpan.FromHours(1);

    public ValidateOptionsResult Validate(string? name, IngestionOptions options)
    {
        var errors = Check(options);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    public static IReadOnlyList<string> Check(IngestionOptions o)
    {
        var errors = new List<string>();

        if (o.PollInterval < TimeSpan.FromMinutes(1))
        {
            errors.Add($"Ingestion:PollInterval phải ≥ 00:01:00 (đang là {o.PollInterval}).");
        }

        if (o.InitialDelay < TimeSpan.Zero || o.InitialDelay > MaxInitialDelay)
        {
            errors.Add($"Ingestion:InitialDelay phải trong 00:00:00..{MaxInitialDelay} (đang là {o.InitialDelay}).");
        }

        if (o.MaxConcurrency < 1 || o.MaxConcurrency > RegionCatalog.All.Count)
        {
            errors.Add($"Ingestion:MaxConcurrency phải trong 1..{RegionCatalog.All.Count} (đang là {o.MaxConcurrency}).");
        }

        if (o.HttpTimeout <= TimeSpan.Zero)
        {
            errors.Add("Ingestion:HttpTimeout phải > 0.");
        }

        if (o.Waqi.MaxStationAge <= TimeSpan.Zero)
        {
            errors.Add("Ingestion:Waqi:MaxStationAge phải > 0.");
        }

        if (!double.IsFinite(o.Waqi.MaxStationDistanceKm) || o.Waqi.MaxStationDistanceKm <= 0)
        {
            errors.Add("Ingestion:Waqi:MaxStationDistanceKm phải là số > 0.");
        }

        if (!Uri.TryCreate(o.OpenMeteo.WeatherUrl, UriKind.Absolute, out _) ||
            !Uri.TryCreate(o.OpenMeteo.AirQualityUrl, UriKind.Absolute, out _) ||
            !Uri.TryCreate(o.Waqi.BaseUrl, UriKind.Absolute, out _))
        {
            errors.Add("Ingestion:OpenMeteo:* và Ingestion:Waqi:BaseUrl phải là URL tuyệt đối.");
        }

        var hasRegion = !string.IsNullOrWhiteSpace(o.Scenario.Region);
        if (hasRegion && RegionCatalog.FindBySlug(o.Scenario.Region!.Trim()) is null)
        {
            errors.Add($"Ingestion:Scenario:Region '{o.Scenario.Region}' không có trong RegionCatalog.");
        }

        if (hasRegion && o.Scenario.Values.Count == 0)
        {
            errors.Add("Ingestion:Scenario:Region có giá trị nhưng Ingestion:Scenario:Values rỗng.");
        }

        if (!hasRegion && o.Scenario.Values.Count > 0)
        {
            errors.Add("Ingestion:Scenario:Values có giá trị nhưng thiếu Ingestion:Scenario:Region.");
        }

        foreach (var (metric, value) in o.Scenario.Values)
        {
            if (!EnviroMetrics.All.Contains(metric))
            {
                errors.Add($"Ingestion:Scenario:Values: metric '{metric}' không thuộc EnviroMetrics.");
            }

            if (!double.IsFinite(value))
            {
                errors.Add($"Ingestion:Scenario:Values: giá trị của '{metric}' phải là số hữu hạn.");
            }
            else if (EnviroMetrics.All.Contains(metric) && !MetricRanges.IsValid(metric, value))
            {
                var (min, max) = MetricRanges.Of(metric);
                errors.Add($"Ingestion:Scenario:Values: '{metric}'={value} ngoài khoảng hợp lệ {min}..{max}.");
            }
        }

        return errors;
    }
}
