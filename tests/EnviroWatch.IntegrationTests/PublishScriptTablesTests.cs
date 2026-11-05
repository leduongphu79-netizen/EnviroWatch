using System.Text.RegularExpressions;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// <c>tools/publish-event.mjs</c> giữ bản sao danh sách slug region và bảng RuleId để publish thủ công.
/// Test này đỏ nếu bản sao lệch khỏi <see cref="RegionCatalog"/> / bảng luật đông cứng.
/// </summary>
public class PublishScriptTablesTests
{
    private static readonly string Script = File.ReadAllText(FindScript());

    [Fact]
    public void Region_slugs_are_in_catalog_order_so_the_computed_guid_matches()
    {
        var block = Regex.Match(Script, @"const REGION_SLUGS = \[(.*?)\];", RegexOptions.Singleline).Groups[1].Value;
        var slugs = Regex.Matches(block, "'([a-z]+)'").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(RegionCatalog.All.Select(r => r.Slug), slugs);
        for (var i = 0; i < slugs.Count; i++)
        {
            Assert.Equal(Guid.Parse($"b0000001-0000-4000-8000-{i + 1:D12}"), RegionCatalog.FindBySlug(slugs[i])!.Id);
        }
    }

    [Fact]
    public void Rule_ids_default_severities_and_single_metrics_match_the_frozen_table()
    {
        var rows = Regex.Matches(Script, @"'([a-z-]+)':\s*\{ id: '([0-9a-f-]{36})', severity: '([a-z]+)'(?:, metric: '([a-z0-9]+)')? \}")
            .Select(m => (Code: m.Groups[1].Value, Id: Guid.Parse(m.Groups[2].Value), Severity: m.Groups[3].Value, Metric: m.Groups[4].Value))
            .ToList();

        Assert.Equal(AlertRuleDisplay.All.Count, rows.Count);
        foreach (var (code, id, severity, metric) in rows)
        {
            var rule = AlertRuleDisplay.FindByCode(code);
            Assert.NotNull(rule);
            Assert.Equal(rule.Id, id);
            Assert.Equal(rule.Severity, severity);
            Assert.Equal(rule.IsComposite ? string.Empty : rule.Conditions[0].Metric, metric);
        }
    }

    private static string FindScript()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "publish-event.mjs");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("Không tìm thấy tools/publish-event.mjs từ thư mục output test.");
    }
}
