using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Domain;

namespace EnviroWatch.Environmental.Api.Tests.Infrastructure;

public static class TestData
{
    /// <summary>Mốc cố định, có phần lẻ dưới micro giây để bắt lỗi quên cắt độ chính xác.</summary>
    public static readonly DateTimeOffset Now = new DateTimeOffset(2026, 11, 7, 3, 15, 2, TimeSpan.Zero).AddTicks(1_234_567);

    public static Region Hanoi => RegionCatalog.FindBySlug("hanoi")!;

    public static Region Delhi => RegionCatalog.FindBySlug("delhi")!;

    public static MeasurementRecorded Msg(
        string metric = "aqi",
        double value = 162,
        DateTimeOffset? at = null,
        Region? region = null,
        string? unit = null,
        string source = "open-meteo") =>
        new((region ?? Hanoi).Id, metric, value, unit ?? MetricDefinitions.Find(metric)?.Unit ?? "", source, at ?? Now);

    public static Measurement Row(
        string metric,
        double value,
        DateTimeOffset at,
        Region? region = null,
        string source = "open-meteo") =>
        new((region ?? Hanoi).Id, metric, TimePrecision.ToStorage(at), value, MetricDefinitions.Find(metric)!.Unit, source, Now);
}
