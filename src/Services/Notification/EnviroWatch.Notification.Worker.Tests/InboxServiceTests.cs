using System.Text.Json;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Domain.InMemory;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Phân trang, trần đếm, chiếu whitelist (design §1–§2).</summary>
public class InboxServiceTests
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly InMemoryInboxStore _store = new();
    private readonly ManualTimeProvider _time = new(TestData.Now);
    private readonly CapturingLoggerProvider _logs = new();

    private InboxService Service()
    {
        var loggers = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        return new InboxService(_store, _time, loggers.CreateLogger<InboxService>());
    }

    private InboxEntry Add(int minute, string? payload = null, Guid? region = null, Guid? rule = null, Guid? user = null)
    {
        var entry = InboxData.Entry(TestData.Now.AddMinutes(minute), payload, region, rule);
        _store.Add(user ?? User, entry);
        return entry;
    }

    [Fact]
    public async Task Pages_walk_the_whole_list_newest_first_without_duplicates_or_gaps()
    {
        var all = Enumerable.Range(0, 5).Select(i => Add(i)).ToList();
        var service = Service();

        var seen = new List<Guid>();
        string? cursor = null;
        for (var i = 0; i < 3; i++)
        {
            var after = cursor is null ? (InboxCursor?)null : Parse(cursor);
            var page = await service.ListAsync(User, false, after, 2, default);
            seen.AddRange(page.Items.Select(x => x.Id));
            cursor = page.NextCursor;
        }

        Assert.Null(cursor);
        Assert.Equal(all.AsEnumerable().Reverse().Select(e => e.Id), seen);
    }

    [Fact]
    public async Task A_page_that_exactly_fills_the_limit_has_no_next_cursor()
    {
        Add(0);
        Add(1);
        var page = await Service().ListAsync(User, false, null, 2, default);
        Assert.Equal(2, page.Items.Count);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Next_cursor_points_at_the_last_item_of_the_page()
    {
        Add(0);
        var middle = Add(1);
        Add(2);
        var page = await Service().ListAsync(User, false, null, 2, default);
        var cursor = Parse(page.NextCursor!);
        Assert.Equal(middle.Id, cursor.Id);
        Assert.Equal(middle.CreatedAt, cursor.CreatedAt);
    }

    [Fact]
    public async Task Unread_only_hides_read_items()
    {
        var read = Add(0);
        var unread = Add(1);
        var service = Service();
        await service.MarkReadAsync(User, read.Id, default);

        var page = await service.ListAsync(User, true, null, 10, default);

        Assert.Equal(unread.Id, Assert.Single(page.Items).Id);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(999, 999, false)]
    [InlineData(1000, 1000, false)]
    [InlineData(1001, 1000, true)]
    [InlineData(1500, 1000, true)]
    public async Task Unread_count_is_capped_at_1000(int rows, int expected, bool capped)
    {
        for (var i = 0; i < rows; i++)
        {
            Add(i);
        }

        Assert.Equal(new UnreadCount(expected, capped), await Service().CountUnreadAsync(User, default));
    }

    [Fact]
    public async Task Mark_read_uses_the_host_clock_cut_to_microseconds_and_keeps_the_first_read_time()
    {
        var entry = Add(0);
        var service = Service();
        var first = TestData.Now.AddTicks(1234567);
        _time.Set(first);

        var once = await service.MarkReadAsync(User, entry.Id, default);
        _time.Advance(TimeSpan.FromHours(1));
        var twice = await service.MarkReadAsync(User, entry.Id, default);

        Assert.Equal(TestData.Now.AddTicks(1234560), once!.ReadAt);
        Assert.Equal(once.ReadAt, twice!.ReadAt);
    }

    [Fact]
    public async Task Marking_something_that_is_not_yours_returns_nothing()
    {
        var other = Add(0, user: Guid.NewGuid());
        Assert.Null(await Service().MarkReadAsync(User, other.Id, default));
        Assert.Null(await Service().MarkAllReadAsync(User, other.Id, default));
    }

    // ---------- chiếu whitelist ----------

    [Fact]
    public async Task Region_rule_and_metric_names_come_from_the_trusted_tables_not_from_the_payload()
    {
        var payload = """
            {"region":{"name":"<evil>"},"ruleName":"<evil>","advice":"Stay in.",
             "conditions":[{"metric":"aqi","name":"<evil>","unit":"<evil>","value":162,"threshold":151,"comparator":">="}]}
            """;
        Add(0, payload);

        var item = Assert.Single((await Service().ListAsync(User, false, null, 1, default)).Items);

        Assert.Equal(new InboxRegion("hanoi", "Hanoi", "Vietnam"), item.Region);
        Assert.Equal("aqi-unhealthy", item.Rule.Code);
        Assert.Equal("Unhealthy air quality", item.Rule.Name);
        var condition = Assert.Single(item.Conditions);
        Assert.Equal(MetricDisplay.NameOf("aqi"), condition.Name);
        Assert.Equal(MetricDisplay.UnitOf("aqi"), condition.Unit);
        Assert.Equal((162d, 151d, ">="), (condition.Value, condition.Threshold, condition.Comparator));
        Assert.Equal("Stay in.", item.Advice);
    }

    [Fact]
    public async Task A_real_payload_written_by_the_mail_path_maps_every_condition()
    {
        Add(0, NoticePayload.ToJson(TestData.Notice(TestData.RespiratoryEvent())), rule: TestData.RespiratoryRisk);

        var item = Assert.Single((await Service().ListAsync(User, false, null, 1, default)).Items);

        Assert.Equal(new[] { "aqi", "humidity" }, item.Conditions.Select(c => c.Metric));
        Assert.Equal(TestData.RespiratoryAdvice, item.Advice);
        Assert.Empty(_logs.Lines.Where(l => l.StartsWith("[Warning]", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Advice_is_cleaned_and_cut()
    {
        var advice = "Stay‮ in\r\nBcc: x" + new string('a', 800);
        var payload = JsonSerializer.Serialize(new
        {
            advice,
            conditions = new[] { new { metric = "aqi", value = 1, threshold = 2, comparator = ">=" } },
        });
        Add(0, payload);

        var item = Assert.Single((await Service().ListAsync(User, false, null, 1, default)).Items);

        Assert.StartsWith("Stay in Bcc: x", item.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", item.Advice);
        Assert.Equal(501, item.Advice.Length); // 500 ký tự + dấu "…" của TextSanitizer
        Assert.EndsWith("…", item.Advice, StringComparison.Ordinal);
    }

    public static TheoryData<string> BrokenPayloads
    {
        get
        {
            const string ok = """{"metric":"aqi","value":1,"threshold":2,"comparator":">="}""";
            return new TheoryData<string>
            {
                "not json SECRETMARKER",
                "[]",
                "{}",
                """{"advice":"x","conditions":{}}""",
                """{"advice":"x","conditions":[]}""",
                """{"conditions":[""" + ok + "]}",
                """{"advice":5,"conditions":[""" + ok + "]}",
                """{"advice":"x","conditions":[5]}""",
                """{"advice":"x","conditions":[{"metric":"radiation","value":1,"threshold":2,"comparator":">="}]}""",
                """{"advice":"x","conditions":[{"metric":"aqi","value":"1","threshold":2,"comparator":">="}]}""",
                """{"advice":"x","conditions":[{"metric":"aqi","value":1,"threshold":"2","comparator":">="}]}""",
                """{"advice":"x","conditions":[{"metric":"aqi","value":1e999,"threshold":2,"comparator":">="}]}""",
                """{"advice":"x","conditions":[{"metric":"aqi","value":1,"threshold":2,"comparator":"=="}]}""",
                """{"advice":"x","conditions":[{"metric":5,"value":1,"threshold":2,"comparator":">="}]}""",
                """{"advice":"x","conditions":[{"metric":"aqi","value":1,"threshold":2,"comparator":5}]}""",
                """{"advice":"x","conditions":[""" + string.Join(',', Enumerable.Repeat(ok, 9)) + "]}",
            };
        }
    }

    [Theory]
    [MemberData(nameof(BrokenPayloads))]
    public async Task A_broken_payload_still_returns_the_notification_without_structure_and_never_logs_content(string payload)
    {
        var entry = Add(0, payload);

        var item = Assert.Single((await Service().ListAsync(User, false, null, 1, default)).Items);

        Assert.Equal(entry.Id, item.Id);
        Assert.Empty(item.Conditions);
        Assert.Equal(string.Empty, item.Advice);
        Assert.Equal(entry.Title, item.Title);
        Assert.Single(_logs.Lines, l => l.Contains("unusable stored payload", StringComparison.Ordinal));
        Assert.DoesNotContain(_logs.Lines, l => l.Contains("SECRETMARKER", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Eight_conditions_are_allowed()
    {
        const string ok = """{"metric":"aqi","value":1,"threshold":2,"comparator":">="}""";
        Add(0, """{"advice":"x","conditions":[""" + string.Join(',', Enumerable.Repeat(ok, 8)) + "]}");

        var item = Assert.Single((await Service().ListAsync(User, false, null, 1, default)).Items);

        Assert.Equal(8, item.Conditions.Count);
    }

    [Fact]
    public async Task Unknown_region_and_rule_get_generic_labels()
    {
        Add(0, region: Guid.NewGuid(), rule: Guid.NewGuid());

        var item = Assert.Single((await Service().ListAsync(User, false, null, 1, default)).Items);

        Assert.Equal(new InboxRegion("unknown", "Unknown region", string.Empty), item.Region);
        Assert.Equal(AlertRuleDisplay.UnknownRuleCode, item.Rule.Code);
        Assert.Equal(AlertRuleDisplay.UnknownRuleName, item.Rule.Name);
        Assert.Single(_logs.Lines, l => l.Contains("missing from the catalog", StringComparison.Ordinal));
    }

    private static InboxCursor Parse(string text)
    {
        Assert.True(InboxCursor.TryParse(text, out var cursor));
        return cursor;
    }
}
