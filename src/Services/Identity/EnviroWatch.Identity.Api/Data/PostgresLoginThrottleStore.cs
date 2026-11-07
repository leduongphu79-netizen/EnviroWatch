using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

public sealed class PostgresLoginThrottleStore : ILoginThrottleStore
{
    private readonly NpgsqlDataSource _db;

    public PostgresLoginThrottleStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<ThrottleState?> GetAsync(byte[] key, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand("SELECT failures, last_failure_at, locked_until FROM login_throttle WHERE email_key = @key");
        cmd.Parameters.Add(Sql.Bytes("key", key));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ThrottleState(r.GetInt32(0), r.GetTime(1), r.GetTimeOrNull(2)) : null;
    }

    public async Task<ThrottleState> RecordFailureAsync(byte[] key, Func<ThrottleState?, ThrottleState> next, DateTimeOffset now, CancellationToken ct)
    {
        // Logic tính khóa ở Domain (thuần, test được); ở đây chỉ bảo đảm đọc-tính-ghi là nguyên tử: chèn dòng rỗng nếu chưa có,
        // rồi SELECT ... FOR UPDATE khóa dòng, nên 20 lần sai song song đếm đủ 20.
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await using (var ensure = new NpgsqlCommand(
            "INSERT INTO login_throttle (email_key, failures, last_failure_at) VALUES (@key, 0, @now) ON CONFLICT (email_key) DO NOTHING", conn, tx))
        {
            ensure.Parameters.Add(Sql.Bytes("key", key));
            ensure.Parameters.Add(Sql.Time("now", now));
            await ensure.ExecuteNonQueryAsync(ct);
        }

        ThrottleState? current;
        await using (var select = new NpgsqlCommand(
            "SELECT failures, last_failure_at, locked_until FROM login_throttle WHERE email_key = @key FOR UPDATE", conn, tx))
        {
            select.Parameters.Add(Sql.Bytes("key", key));
            await using var r = await select.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            var failures = r.GetInt32(0);
            current = failures == 0 ? null : new ThrottleState(failures, r.GetTime(1), r.GetTimeOrNull(2));
        }

        var state = next(current);
        await using (var update = new NpgsqlCommand(
            "UPDATE login_throttle SET failures = @failures, last_failure_at = @last, locked_until = @until WHERE email_key = @key", conn, tx))
        {
            update.Parameters.Add(Sql.Bytes("key", key));
            update.Parameters.AddWithValue("failures", state.Failures);
            update.Parameters.Add(Sql.Time("last", state.LastFailureAt));
            update.Parameters.Add(Sql.Time("until", state.LockedUntil));
            await update.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return state;
    }

    public async Task ClearAsync(byte[] key, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand("DELETE FROM login_throttle WHERE email_key = @key");
        cmd.Parameters.Add(Sql.Bytes("key", key));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> DeleteStaleAsync(DateTimeOffset lastFailureBefore, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            "DELETE FROM login_throttle WHERE last_failure_at < @before AND (locked_until IS NULL OR locked_until < @before)");
        cmd.Parameters.Add(Sql.Time("before", lastFailureBefore));
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
