using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Bảng luật của Notification (<see cref="AlertRuleDisplay"/>) là BẢN SAO đông cứng của Alert
/// (<see cref="AlertRuleCatalog"/> + <see cref="AlertRuleIds"/>), vì contract không mang tên luật / advice /
/// comparator của luật đơn. Test này ĐỎ ngay khi ai đổi một luật bên Alert (thêm, bớt, đổi Guid, tên,
/// severity, advice, metric, comparator, ngưỡng) mà không đổi theo bên Notification — và ngược lại.
/// </summary>
public class AlertRuleTableCrossCheckTests
{
    [Fact]
    public void Both_tables_contain_exactly_the_same_rule_ids()
    {
        var alertIds = AlertRuleCatalog.Default.Select(r => r.Id).OrderBy(x => x).ToList();
        var notificationIds = AlertRuleDisplay.All.Select(r => r.Id).OrderBy(x => x).ToList();

        Assert.Equal(alertIds, notificationIds);
        Assert.Equal(AlertRuleIds.All.Values.OrderBy(x => x), notificationIds);
    }

    [Fact]
    public void Every_rule_matches_field_by_field()
    {
        foreach (var alert in AlertRuleCatalog.Default)
        {
            var copy = AlertRuleDisplay.Find(alert.Id);
            Assert.True(copy is not null, $"Luật '{alert.Code}' ({alert.Id}) có ở Alert nhưng thiếu ở Notification.AlertRuleDisplay");

            Assert.Equal(alert.Code, copy.Code);
            Assert.Equal(alert.Name, copy.Name);
            Assert.Equal(alert.Severity, copy.Severity);
            Assert.Equal(alert.Advice, copy.Advice);
            Assert.Equal(alert.IsComposite, copy.IsComposite);
            Assert.Equal(AlertRuleIds.For(alert.Code), copy.Id);

            Assert.Equal(alert.Conditions.Count, copy.Conditions.Count);
            for (var i = 0; i < alert.Conditions.Count; i++)
            {
                var a = alert.Conditions[i];
                var n = copy.Conditions[i];
                Assert.Equal(a.Metric, n.Metric);
                Assert.Equal(a.Op.ToSymbol(), n.Comparator);
                Assert.Equal(a.Threshold, n.Threshold);
            }
        }
    }
}
