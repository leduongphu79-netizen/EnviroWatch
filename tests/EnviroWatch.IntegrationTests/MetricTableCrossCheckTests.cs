using EnviroWatch.Environmental.Api.Domain;
using AlertMetrics = EnviroWatch.Alert.Worker.Domain.MetricCatalog;
using IngestionMetrics = EnviroWatch.Ingestion.Worker.Domain.MetricUnits;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Environmental giữ bảng metric riêng (<see cref="MetricDefinitions"/>, design §13 câu 11) vì contract không mang
/// đơn vị chuẩn / số lẻ / thứ tự hiển thị. Test này ĐỎ ngay khi bảng của Environmental lệch Alert (<c>MetricCatalog</c>)
/// hoặc Ingestion (<c>MetricUnits</c>). TODO Phase 2: gom một bảng dùng chung ở BuildingBlocks.
/// </summary>
public class MetricTableCrossCheckTests
{
    [Fact]
    public void Display_order_matches_ingestion()
    {
        Assert.Equal(IngestionMetrics.Ordered, MetricDefinitions.OrderedNames);
    }

    [Fact]
    public void Units_match_alert_and_ingestion()
    {
        foreach (var d in MetricDefinitions.Ordered)
        {
            Assert.True(d.Unit == IngestionMetrics.Of(d.Metric), $"{d.Metric}: Environmental '{d.Unit}' ≠ Ingestion '{IngestionMetrics.Of(d.Metric)}'");
            Assert.True(d.Unit == AlertMetrics.UnitOf(d.Metric), $"{d.Metric}: Environmental '{d.Unit}' ≠ Alert '{AlertMetrics.UnitOf(d.Metric)}'");
        }
    }

    [Fact]
    public void Display_decimals_match_ingestion()
    {
        foreach (var d in MetricDefinitions.Ordered)
        {
            Assert.True(d.Decimals == IngestionMetrics.DecimalsOf(d.Metric), $"{d.Metric}: decimals lệch");
        }
    }
}
