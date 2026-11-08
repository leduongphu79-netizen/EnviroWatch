using System.Text;
using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Npgsql;
using NpgsqlTypes;
using Xunit.Abstractions;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Database riêng 200 000 dòng, dùng chung cho các ca EXPLAIN của lớp này.</summary>
public sealed class InboxExplainDatabase : IAsyncLifetime
{
    public const int HeavyUserRows = 100_000;
    public const int OtherUsers = 1000;
    public const int RowsPerOtherUser = 100;

    public static readonly Guid HeavyUser = UserId(0);

    private static readonly DateTimeOffset Base = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public PostgresTestDatabase Db { get; } = new();

    public static Guid UserId(int n) => Guid.Parse($"c1000000-0000-4000-8000-{n:D12}");

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        var notice = TestData.Notice(TestData.AqiEvent());

        await using var subs = Db.DataSource.CreateCommand(
            $"""
            INSERT INTO subscriptions (id, user_id, email, display_name, region_id, min_severity, origin)
            SELECT gen_random_uuid(), ('c1000000-0000-4000-8000-' || lpad(g::text, 12, '0'))::uuid, 'u' || g || '@test.invalid', '', @region, 'warning', 'identity'
            FROM generate_series(0, {OtherUsers}) g
            """);
        subs.Parameters.AddWithValue("region", notice.Region.Id);
        await subs.ExecuteNonQueryAsync();

        // Nội dung thật do đường gửi mail render, để kích thước dòng đo được là kích thước thật.
        await using var rows = Db.DataSource.CreateCommand(
            $"""
            INSERT INTO notifications (id, user_id, subscription_id, region_id, rule_id, alert_since, kind, severity, title, body, payload, created_at, read_at)
            SELECT gen_random_uuid(), s.user_id, s.id, s.region_id, @rule, @base + make_interval(secs => n), 'single', 'warning', @title, @body, @payload,
                   @base + make_interval(secs => n),
                   CASE WHEN n % 10 < 7 THEN @base + make_interval(secs => n + 60) END
            FROM subscriptions s
            CROSS JOIN LATERAL generate_series(1, CASE WHEN s.user_id = @heavy THEN {HeavyUserRows} ELSE {RowsPerOtherUser} END) n
            """);
        rows.CommandTimeout = 300;
        rows.Parameters.AddWithValue("rule", notice.Key.RuleId);
        rows.Parameters.AddWithValue("base", Base);
        rows.Parameters.AddWithValue("heavy", HeavyUser);
        rows.Parameters.AddWithValue("title", EmailRenderer.Subject(notice));
        rows.Parameters.AddWithValue("body", EmailRenderer.InAppBody(notice));
        rows.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = NoticePayload.ToJson(notice) });
        await rows.ExecuteNonQueryAsync();

        await using var vacuum = Db.DataSource.CreateCommand("VACUUM ANALYZE notifications");
        vacuum.CommandTimeout = 300;
        await vacuum.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => Db.DisposeAsync();
}

/// <summary>
/// Kế hoạch thực tế của ĐÚNG các câu SQL của <see cref="PostgresInboxStore"/> trên 200 000 dòng (design §3.2). Xem kế hoạch: chạy với
/// <c>--logger "console;verbosity=detailed"</c>.
/// </summary>
public sealed class InboxExplainTests : IClassFixture<InboxExplainDatabase>
{
    private readonly InboxExplainDatabase _f;
    private readonly ITestOutputHelper _output;

    public InboxExplainTests(InboxExplainDatabase f, ITestOutputHelper output)
    {
        _f = f;
        _output = output;
    }

    private async Task<string> ExplainAsync(string title, string sql, Action<NpgsqlCommand> bind, bool rollback = false)
    {
        await using var conn = await _f.Db.DataSource.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS) " + sql, conn, tx);
        bind(cmd);
        var plan = new StringBuilder();
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                plan.AppendLine(reader.GetString(0));
            }
        }

        await tx.RollbackAsync();
        _output.WriteLine($"=== {title}\n{plan}");
        return plan.ToString();
    }

    private static void AssertIndexOnly(string plan, string index)
    {
        Assert.Contains(index, plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Seq Scan", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Sort  (", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Sort Method", plan, StringComparison.Ordinal);
    }

    private async Task<InboxCursor> CursorAtAsync(int offset, bool unreadOnly)
    {
        await using var cmd = _f.Db.DataSource.CreateCommand(
            $"SELECT created_at, id FROM notifications WHERE user_id = @user {(unreadOnly ? "AND read_at IS NULL" : string.Empty)} ORDER BY created_at DESC, id DESC OFFSET {offset} LIMIT 1");
        cmd.Parameters.AddWithValue("user", InboxExplainDatabase.HeavyUser);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new InboxCursor(reader.GetFieldValue<DateTimeOffset>(0), reader.GetGuid(1));
    }

    private static void BindList(NpgsqlCommand c, InboxCursor? cursor = null)
    {
        c.Parameters.AddWithValue("user", InboxExplainDatabase.HeavyUser);
        c.Parameters.AddWithValue("take", 21);
        if (cursor is { } value)
        {
            c.Parameters.AddWithValue("created", value.CreatedAt);
            c.Parameters.AddWithValue("id", value.Id);
        }
    }

    [Fact]
    public async Task The_table_really_has_200000_rows_and_reports_its_size()
    {
        Assert.Equal(200_000L, await _f.Db.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        var size = await _f.Db.ScalarAsync<long>("SELECT pg_total_relation_size('notifications')");
        var table = await _f.Db.ScalarAsync<long>("SELECT pg_table_size('notifications')");
        var avg = await _f.Db.ScalarAsync<decimal>("SELECT round(avg(pg_column_size(n.*)), 0) FROM notifications n");
        _output.WriteLine($"total={size / 1024 / 1024} MB, table(+toast)={table / 1024 / 1024} MB, indexes={(size - table) / 1024 / 1024} MB, avg row={avg} B, per row incl. indexes={size / 200_000} B");
    }

    [Fact]
    public async Task First_page_uses_the_keyset_index_without_sorting()
    {
        var plan = await ExplainAsync("list, first page", PostgresInboxStore.ListSql(false, false), c => BindList(c));
        AssertIndexOnly(plan, "ix_notifications_user_created");
    }

    [Fact]
    public async Task A_deep_page_stays_on_the_index_with_the_cursor_in_the_index_condition()
    {
        var cursor = await CursorAtAsync(90_000, false);
        var plan = await ExplainAsync("list, 90 000 rows deep", PostgresInboxStore.ListSql(false, true), c => BindList(c, cursor));
        AssertIndexOnly(plan, "ix_notifications_user_created");
        Assert.Contains("Index Cond", plan, StringComparison.Ordinal);
        Assert.Contains("created_at", plan, StringComparison.Ordinal);
        Assert.Contains("rows=21", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Rows Removed by Filter", plan, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unread_page_uses_the_partial_index()
    {
        var plan = await ExplainAsync("list, unread", PostgresInboxStore.ListSql(true, false), c => BindList(c));
        AssertIndexOnly(plan, "ix_notifications_user_unread_keyset");
    }

    [Fact]
    public async Task A_deep_unread_page_uses_the_partial_index()
    {
        var cursor = await CursorAtAsync(25_000, true);
        var plan = await ExplainAsync("list, unread, 25 000 rows deep", PostgresInboxStore.ListSql(true, true), c => BindList(c, cursor));
        AssertIndexOnly(plan, "ix_notifications_user_unread_keyset");
    }

    [Fact]
    public async Task Unread_count_uses_the_partial_index_and_stops_at_the_cap()
    {
        var plan = await ExplainAsync("unread-count (heavy user, capped)", PostgresInboxStore.CountUnreadSql, c =>
        {
            c.Parameters.AddWithValue("user", InboxExplainDatabase.HeavyUser);
            c.Parameters.AddWithValue("limit", InboxService.UnreadCap + 1);
        });
        AssertIndexOnly(plan, "ix_notifications_user_unread_keyset");
        Assert.Contains("rows=1001", plan, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unread_count_of_an_ordinary_user_is_cheap()
    {
        var plan = await ExplainAsync("unread-count (ordinary user)", PostgresInboxStore.CountUnreadSql, c =>
        {
            c.Parameters.AddWithValue("user", InboxExplainDatabase.UserId(7));
            c.Parameters.AddWithValue("limit", InboxService.UnreadCap + 1);
        });
        AssertIndexOnly(plan, "ix_notifications_user_unread_keyset");
    }

    [Fact]
    public async Task Mark_read_goes_through_the_primary_key()
    {
        var cursor = await CursorAtAsync(100, false);
        var plan = await ExplainAsync("mark read", PostgresInboxStore.MarkReadSql, c =>
        {
            c.Parameters.AddWithValue("user", InboxExplainDatabase.HeavyUser);
            c.Parameters.AddWithValue("id", cursor.Id);
            c.Parameters.AddWithValue("now", DateTimeOffset.UtcNow);
        });
        AssertIndexOnly(plan, "notifications_pkey");
    }

    [Fact]
    public async Task Mark_all_finds_the_anchor_by_primary_key_and_walks_the_partial_index()
    {
        var cursor = await CursorAtAsync(29_000, true);
        var plan = await ExplainAsync("mark all (about 1000 unread older than anchor)", PostgresInboxStore.MarkAllReadSql, c =>
        {
            c.Parameters.AddWithValue("user", InboxExplainDatabase.HeavyUser);
            c.Parameters.AddWithValue("upto", cursor.Id);
            c.Parameters.AddWithValue("now", DateTimeOffset.UtcNow);
        });
        Assert.Contains("notifications_pkey", plan, StringComparison.Ordinal);
        Assert.Contains("ix_notifications_user_unread_keyset", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Seq Scan", plan, StringComparison.Ordinal);
    }
}
