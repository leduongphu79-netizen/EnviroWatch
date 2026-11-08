using EnviroWatch.Notification.Worker.Domain.Inbox;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Data;

/// <summary>
/// <see cref="IInboxStore"/> trên <c>notification_db</c>. Mọi câu lệnh có <c>user_id = @user</c>. Câu SQL là hằng (test EXPLAIN chạy ĐÚNG các câu này), hai biến thể
/// lọc chưa đọc viết tường minh: điều kiện <c>read_at IS NULL</c> phải nằm trong văn bản câu lệnh thì planner mới chọn được index một phần.
/// </summary>
public sealed class PostgresInboxStore : IInboxStore
{
    private const string Columns = "id, region_id, rule_id, kind, severity, title, body, payload::text, alert_since, created_at, read_at";

    /// <summary>Consumer dùng chung pool: API không được giữ kết nối lâu.</summary>
    private const int CommandTimeoutSeconds = 5;

    public const string CountUnreadSql =
        "SELECT count(*) FROM (SELECT 1 FROM notifications WHERE user_id = @user AND read_at IS NULL LIMIT @limit) s";

    // COALESCE thay cho "AND read_at IS NULL": cần trả về dòng cả khi đã đọc, và trong một câu UPDATE thì giá trị đọc sau khi chờ khóa dòng là bản mới nhất, nên hai
    // lần gọi song song đều trả đúng thời điểm đọc đầu tiên.
    public const string MarkReadSql =
        $"UPDATE notifications SET read_at = COALESCE(read_at, @now) WHERE id = @id AND user_id = @user RETURNING {Columns}";

    public const string MarkAllReadSql =
        """
        WITH anchor AS (
          SELECT created_at, id FROM notifications WHERE id = @upto AND user_id = @user
        ), upd AS (
          UPDATE notifications n
          SET read_at = @now
          FROM anchor a
          WHERE n.user_id = @user AND n.read_at IS NULL AND (n.created_at, n.id) <= (a.created_at, a.id)
          RETURNING 1
        )
        SELECT (SELECT count(*) FROM anchor), (SELECT count(*) FROM upd)
        """;

    private readonly NpgsqlDataSource _db;

    public PostgresInboxStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public static string ListSql(bool unreadOnly, bool withCursor) =>
        $"""
        SELECT {Columns}
        FROM notifications
        WHERE user_id = @user
          {(unreadOnly ? "AND read_at IS NULL" : string.Empty)}
          {(withCursor ? "AND (created_at, id) < (@created, @id)" : string.Empty)}
        ORDER BY created_at DESC, id DESC
        LIMIT @take
        """;

    public async Task<IReadOnlyList<InboxEntry>> ListAsync(Guid userId, bool unreadOnly, InboxCursor? after, int take, CancellationToken ct)
    {
        await using var cmd = Command(ListSql(unreadOnly, after is not null));
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("take", take);
        if (after is { } cursor)
        {
            cmd.Parameters.AddWithValue("created", cursor.CreatedAt.ToUniversalTime());
            cmd.Parameters.AddWithValue("id", cursor.Id);
        }

        var result = new List<InboxEntry>(take);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(Read(reader));
        }

        return result;
    }

    public async Task<int> CountUnreadAsync(Guid userId, int limit, CancellationToken ct)
    {
        await using var cmd = Command(CountUnreadSql);
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("limit", limit);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<InboxEntry?> MarkReadAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = Command(MarkReadSql);
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("now", now.ToUniversalTime());

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Read(reader) : null;
    }

    public async Task<int?> MarkAllReadAsync(Guid userId, Guid upTo, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = Command(MarkAllReadSql);
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("upto", upTo);
        cmd.Parameters.AddWithValue("now", now.ToUniversalTime());

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return reader.GetInt64(0) == 0 ? null : Convert.ToInt32(reader.GetInt64(1));
    }

    private NpgsqlCommand Command(string sql)
    {
        var cmd = _db.CreateCommand(sql);
        cmd.CommandTimeout = CommandTimeoutSeconds;
        return cmd;
    }

    private static InboxEntry Read(NpgsqlDataReader r) => new(
        r.GetGuid(0),
        r.GetGuid(1),
        r.GetGuid(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetString(6),
        r.GetString(7),
        r.GetFieldValue<DateTimeOffset>(8),
        r.GetFieldValue<DateTimeOffset>(9),
        r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10));
}
