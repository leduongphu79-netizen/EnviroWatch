using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Domain.InMemory;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Cùng một bộ ca cho bản in-memory và Postgres: API test trên in-memory chỉ đáng tin nếu hai bản cùng ngữ nghĩa.</summary>
public abstract class InboxStoreContractTests
{
    protected static readonly Guid A = Guid.Parse("e0000000-0000-4000-8000-00000000000a");
    protected static readonly Guid B = Guid.Parse("e0000000-0000-4000-8000-00000000000b");

    private static readonly DateTimeOffset T0 = new(2026, 11, 8, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ReadTime = new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

    protected abstract IInboxStore Store { get; }

    protected abstract Task AddAsync(Guid user, InboxEntry entry);

    private async Task<InboxEntry> Add(Guid user, int minute, Guid? id = null, DateTimeOffset? readAt = null)
    {
        var entry = InboxData.Entry(T0.AddMinutes(minute), id: id, readAt: readAt);
        await AddAsync(user, entry);
        return entry;
    }

    private Task<IReadOnlyList<InboxEntry>> All(Guid user) => Store.ListAsync(user, false, null, 1000, default);

    [Fact]
    public async Task List_returns_only_the_callers_rows_newest_first()
    {
        var a1 = await Add(A, 1);
        var a2 = await Add(A, 3);
        await Add(B, 2);

        Assert.Equal(new[] { a2.Id, a1.Id }, (await All(A)).Select(e => e.Id));
    }

    [Fact]
    public async Task List_round_trips_every_column()
    {
        var entry = InboxData.Entry(T0.AddTicks(1230), readAt: ReadTime.AddTicks(4560));
        await AddAsync(A, entry);

        var read = Assert.Single(await All(A));

        Assert.Equal(entry.Id, read.Id);
        Assert.Equal(entry.RegionId, read.RegionId);
        Assert.Equal(entry.RuleId, read.RuleId);
        Assert.Equal(entry.Kind, read.Kind);
        Assert.Equal(entry.Severity, read.Severity);
        Assert.Equal(entry.Title, read.Title);
        Assert.Equal(entry.Body, read.Body);
        Assert.Contains("\"metric\"", read.PayloadJson);
        Assert.Equal(entry.CreatedAt, read.CreatedAt);
        Assert.Equal(entry.ReadAt, read.ReadAt);
    }

    [Fact]
    public async Task Take_limits_the_page()
    {
        await Add(A, 1);
        var newest = await Add(A, 2);

        var page = await Store.ListAsync(A, false, null, 1, default);

        Assert.Equal(newest.Id, Assert.Single(page).Id);
    }

    [Fact]
    public async Task Unread_only_filters()
    {
        await Add(A, 1, readAt: ReadTime);
        var unread = await Add(A, 2);

        Assert.Equal(unread.Id, Assert.Single(await Store.ListAsync(A, true, null, 10, default)).Id);
    }

    [Fact]
    public async Task Cursor_is_exclusive_and_goes_older()
    {
        var old = await Add(A, 1);
        var middle = await Add(A, 2);
        await Add(A, 3);

        var after = await Store.ListAsync(A, false, new InboxCursor(middle.CreatedAt, middle.Id), 10, default);

        Assert.Equal(old.Id, Assert.Single(after).Id);
    }

    [Fact]
    public async Task Rows_with_the_same_timestamp_are_ordered_by_id_and_cursor_splits_them_without_loss()
    {
        var low = Guid.Parse("00000000-0000-4000-8000-000000000001");
        var mid = Guid.Parse("7fffffff-0000-4000-8000-000000000002");
        var high = Guid.Parse("ffffffff-0000-4000-8000-000000000003");
        foreach (var id in new[] { mid, high, low })
        {
            await Add(A, 1, id);
        }

        var first = await Store.ListAsync(A, false, null, 2, default);
        Assert.Equal(new[] { high, mid }, first.Select(e => e.Id));

        var rest = await Store.ListAsync(A, false, new InboxCursor(first[^1].CreatedAt, first[^1].Id), 2, default);
        Assert.Equal(low, Assert.Single(rest).Id);
    }

    [Fact]
    public async Task A_new_row_arriving_between_pages_causes_neither_duplicate_nor_gap()
    {
        var one = await Add(A, 1);
        var two = await Add(A, 2);
        var three = await Add(A, 3);

        var first = await Store.ListAsync(A, false, null, 2, default);
        await Add(A, 9); // đến sau khi trang đầu đã tải
        var second = await Store.ListAsync(A, false, new InboxCursor(first[^1].CreatedAt, first[^1].Id), 2, default);

        Assert.Equal(new[] { three.Id, two.Id, one.Id }, first.Concat(second).Select(e => e.Id));
    }

    [Fact]
    public async Task Count_is_per_user_unread_and_limited()
    {
        await Add(A, 1);
        await Add(A, 2);
        await Add(A, 3);
        await Add(A, 4, readAt: ReadTime);
        await Add(B, 5);

        Assert.Equal(3, await Store.CountUnreadAsync(A, 10, default));
        Assert.Equal(2, await Store.CountUnreadAsync(A, 2, default));
        Assert.Equal(1, await Store.CountUnreadAsync(B, 10, default));
        Assert.Equal(0, await Store.CountUnreadAsync(Guid.NewGuid(), 10, default));
    }

    [Fact]
    public async Task Mark_read_sets_the_time_and_returns_the_row()
    {
        var entry = await Add(A, 1);

        var marked = await Store.MarkReadAsync(A, entry.Id, ReadTime, default);

        Assert.Equal(entry.Id, marked!.Id);
        Assert.Equal(ReadTime, marked.ReadAt);
        Assert.Equal(ReadTime, Assert.Single(await All(A)).ReadAt);
    }

    [Fact]
    public async Task Mark_read_twice_keeps_the_first_time()
    {
        var entry = await Add(A, 1);
        await Store.MarkReadAsync(A, entry.Id, ReadTime, default);

        var again = await Store.MarkReadAsync(A, entry.Id, ReadTime.AddHours(5), default);

        Assert.Equal(ReadTime, again!.ReadAt);
    }

    [Fact]
    public async Task Mark_read_on_another_users_row_changes_nothing()
    {
        var bs = await Add(B, 1);

        Assert.Null(await Store.MarkReadAsync(A, bs.Id, ReadTime, default));
        Assert.Null(Assert.Single(await All(B)).ReadAt);
    }

    [Fact]
    public async Task Mark_read_on_an_unknown_id_returns_null() =>
        Assert.Null(await Store.MarkReadAsync(A, Guid.NewGuid(), ReadTime, default));

    [Fact]
    public async Task Mark_all_covers_the_anchor_and_everything_older_only()
    {
        var older = await Add(A, 1);
        var anchor = await Add(A, 2);
        var newer = await Add(A, 3);

        Assert.Equal(2, await Store.MarkAllReadAsync(A, anchor.Id, ReadTime, default));

        var rows = (await All(A)).ToDictionary(e => e.Id);
        Assert.Equal(ReadTime, rows[older.Id].ReadAt);
        Assert.Equal(ReadTime, rows[anchor.Id].ReadAt);
        Assert.Null(rows[newer.Id].ReadAt);
    }

    [Fact]
    public async Task Mark_all_does_not_overwrite_earlier_read_times_or_count_them()
    {
        var firstRead = ReadTime.AddDays(-1);
        var already = await Add(A, 1, readAt: firstRead);
        var anchor = await Add(A, 2);

        Assert.Equal(1, await Store.MarkAllReadAsync(A, anchor.Id, ReadTime, default));

        Assert.Equal(firstRead, (await All(A)).Single(e => e.Id == already.Id).ReadAt);
    }

    [Fact]
    public async Task Mark_all_uses_the_id_tie_break_at_the_same_timestamp()
    {
        var low = Guid.Parse("00000000-0000-4000-8000-000000000001");
        var anchor = Guid.Parse("7fffffff-0000-4000-8000-000000000002");
        var high = Guid.Parse("ffffffff-0000-4000-8000-000000000003");
        foreach (var id in new[] { low, anchor, high })
        {
            await Add(A, 1, id);
        }

        Assert.Equal(2, await Store.MarkAllReadAsync(A, anchor, ReadTime, default));

        var rows = (await All(A)).ToDictionary(e => e.Id);
        Assert.NotNull(rows[low].ReadAt);
        Assert.NotNull(rows[anchor].ReadAt);
        Assert.Null(rows[high].ReadAt);
    }

    [Fact]
    public async Task Mark_all_never_touches_another_users_rows()
    {
        var anchor = await Add(A, 5);
        await Add(B, 1);

        Assert.Equal(1, await Store.MarkAllReadAsync(A, anchor.Id, ReadTime, default));

        Assert.Null(Assert.Single(await All(B)).ReadAt);
    }

    [Fact]
    public async Task Mark_all_with_another_users_anchor_or_an_unknown_id_is_null_and_changes_nothing()
    {
        await Add(A, 1);
        var bs = await Add(B, 2);

        Assert.Null(await Store.MarkAllReadAsync(A, bs.Id, ReadTime, default));
        Assert.Null(await Store.MarkAllReadAsync(A, Guid.NewGuid(), ReadTime, default));

        Assert.Null(Assert.Single(await All(A)).ReadAt);
        Assert.Null(Assert.Single(await All(B)).ReadAt);
    }

    [Fact]
    public async Task Mark_all_on_an_already_read_anchor_is_found_and_marks_older_unread()
    {
        var older = await Add(A, 1);
        var anchor = await Add(A, 2, readAt: ReadTime);

        Assert.Equal(1, await Store.MarkAllReadAsync(A, anchor.Id, ReadTime.AddHours(1), default));

        Assert.NotNull((await All(A)).Single(e => e.Id == older.Id).ReadAt);
    }
}

public sealed class InMemoryInboxStoreContractTests : InboxStoreContractTests
{
    private readonly InMemoryInboxStore _store = new();

    protected override IInboxStore Store => _store;

    protected override Task AddAsync(Guid user, InboxEntry entry)
    {
        _store.Add(user, entry);
        return Task.CompletedTask;
    }
}

[Collection("postgres")]
public sealed class PostgresInboxStoreContractTests : InboxStoreContractTests, IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;

    public PostgresInboxStoreContractTests(PostgresTestDatabase db)
    {
        _db = db;
        Store = new PostgresInboxStore(db.DataSource);
    }

    protected override IInboxStore Store { get; }

    public Task InitializeAsync() => _db.ResetAsync([]);

    public Task DisposeAsync() => Task.CompletedTask;

    protected override Task AddAsync(Guid user, InboxEntry entry) => InboxData.InsertAsync(_db.DataSource, user, entry);

    [Fact]
    public async Task Twenty_concurrent_mark_reads_all_report_the_same_first_time()
    {
        var entry = InboxData.Entry(new DateTimeOffset(2026, 11, 8, 8, 0, 0, TimeSpan.Zero));
        await AddAsync(A, entry);
        var start = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => Store.MarkReadAsync(A, entry.Id, start.AddSeconds(i), default)));

        Assert.Single(results.Select(r => r!.ReadAt).Distinct());
        Assert.Equal(results[0]!.ReadAt, Assert.Single(await Store.ListAsync(A, false, null, 1, default)).ReadAt);
    }

    [Fact]
    public async Task Concurrent_mark_alls_count_each_row_once()
    {
        var t = new DateTimeOffset(2026, 11, 8, 8, 0, 0, TimeSpan.Zero);
        var entries = Enumerable.Range(0, 30).Select(i => InboxData.Entry(t.AddMinutes(i))).ToList();
        foreach (var e in entries)
        {
            await AddAsync(A, e);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Store.MarkAllReadAsync(A, entries[^1].Id, t.AddHours(10), default)));

        Assert.Equal(30, results.Sum(r => r!.Value));
        Assert.Equal(0, await Store.CountUnreadAsync(A, 100, default));
    }

    [Fact]
    public async Task Every_statement_filters_by_user()
    {
        foreach (var sql in new[]
        {
            PostgresInboxStore.ListSql(false, false), PostgresInboxStore.ListSql(true, true), PostgresInboxStore.CountUnreadSql,
            PostgresInboxStore.MarkReadSql, PostgresInboxStore.MarkAllReadSql,
        })
        {
            Assert.Contains("user_id = @user", sql, StringComparison.Ordinal);
        }

        await Task.CompletedTask;
    }
}
