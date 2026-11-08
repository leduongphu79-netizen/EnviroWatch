using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Bootstrapper cho API đọc (design §3): chạy được trên DB Phase 0 và DB đã có bảng Phase 1, lặp lại không lỗi.</summary>
public sealed class InboxSchemaTests
{
    private static Task<long> IndexCount(PostgresTestDatabase db, string name) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM pg_indexes WHERE tablename = 'notifications' AND indexname = '{name}'");

    private static async Task AssertInboxSchemaAsync(PostgresTestDatabase db)
    {
        Assert.Equal(1L, await IndexCount(db, "ix_notifications_user_created"));
        Assert.Equal(1L, await IndexCount(db, "ix_notifications_user_unread_keyset"));
        Assert.Equal(0L, await IndexCount(db, "ix_notifications_user_unread"));
        Assert.Equal(
            "timestamp with time zone|YES",
            await db.ScalarAsync<string>("SELECT data_type || '|' || is_nullable FROM information_schema.columns WHERE table_name = 'notifications' AND column_name = 'read_at'"));
    }

    [Fact]
    public async Task Bootstrapper_on_a_phase_0_database_creates_everything_and_is_repeatable()
    {
        var db = new PostgresTestDatabase();
        await db.InitializeAsync(); // InitializeAsync = "SchemaMarkers" có sẵn rồi chạy bootstrapper
        try
        {
            await AssertInboxSchemaAsync(db);
            await db.BootstrapAsync();
            await db.BootstrapAsync();
            await AssertInboxSchemaAsync(db);
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task Bootstrapper_on_a_phase_1_database_replaces_the_old_index_and_keeps_the_rows()
    {
        var db = new PostgresTestDatabase();
        await db.InitializeAsync();
        try
        {
            // Trạng thái notification_db hiện tại: index cũ còn, hai index mới chưa có, đã có dữ liệu.
            await db.ExecAsync(
                """
                DROP INDEX ix_notifications_user_created;
                DROP INDEX ix_notifications_user_unread_keyset;
                CREATE INDEX ix_notifications_user_unread ON notifications (user_id, created_at DESC) WHERE read_at IS NULL;
                """);
            await db.ResetAsync([]);
            await InboxData.InsertAsync(db.DataSource, Guid.NewGuid(), InboxData.Entry(TestData.Now));

            await db.BootstrapAsync();

            await AssertInboxSchemaAsync(db);
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    /// <summary>Bài học <c>{read}</c> của Identity: <c>ExecuteSqlRawAsync</c> coi dấu ngoặc nhọn là chỗ giữ tham số, service chết lúc khởi động.</summary>
    [Fact]
    public void Bootstrapper_sql_has_no_curly_braces()
    {
        Assert.DoesNotContain("{", NotificationDbBootstrapper.Sql);
        Assert.DoesNotContain("}", NotificationDbBootstrapper.Sql);
    }
}
