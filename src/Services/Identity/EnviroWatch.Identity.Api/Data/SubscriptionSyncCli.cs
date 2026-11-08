using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

/// <summary>
/// Xếp lại toàn bộ người dùng vào hàng đợi phát snapshot (docs/subscription-sync-design.md §5):
/// <c>docker compose run --rm --no-deps identity-api --republish-subscriptions [--dry-run]</c>.
/// </summary>
/// <remarks>
/// TĂNG <c>version</c> chứ không đặt <c>published_version = 0</c>: message mang cùng <c>Version</c> sẽ bị Notification bỏ qua nếu bảng
/// trạng thái bên đó còn nguyên. Lệnh chỉ ghi DB, không chạm RabbitMQ: publisher của service đang chạy lo phần gửi, nên giới hạn tốc độ
/// không có đường vòng. Như <see cref="AdminCli"/>, chỉ cần chuỗi kết nối, không đọc khóa ký.
/// </remarks>
public static class SubscriptionSyncCli
{
    public const string Verb = "--republish-subscriptions";
    public const string DryRunFlag = "--dry-run";

    public const int ExitOk = 0;
    public const int ExitError = 1;
    public const int ExitUsage = 2;

    public sealed record Command(bool DryRun, bool Valid);

    public static bool TryParse(string[] args, out Command? command)
    {
        command = null;
        var index = Array.IndexOf(args, Verb);
        if (index < 0)
        {
            return false;
        }

        var rest = args.Skip(index + 1).ToArray();
        command = new Command(rest.Contains(DryRunFlag), rest.All(a => a == DryRunFlag));
        return true;
    }

    public static async Task<int> RunAsync(Command command, IConfiguration configuration, TextWriter output, CancellationToken ct)
    {
        if (!command.Valid)
        {
            await output.WriteLineAsync($"Usage: {Verb} [{DryRunFlag}]");
            return ExitUsage;
        }

        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            await output.WriteLineAsync("ConnectionStrings:Default is not configured.");
            return ExitError;
        }

        try
        {
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            if (command.DryRun)
            {
                await using var count = dataSource.CreateCommand("SELECT count(*), count(*) FILTER (WHERE published_version < version) FROM users");
                await using var r = await count.ExecuteReaderAsync(ct);
                await r.ReadAsync(ct);
                await output.WriteLineAsync($"Dry run: {r.GetInt64(0)} user(s) would be queued ({r.GetInt64(1)} already waiting). Nothing changed.");
                return ExitOk;
            }

            await using var requeue = dataSource.CreateCommand("UPDATE users SET version = version + 1");
            var queued = await requeue.ExecuteNonQueryAsync(ct);
            await output.WriteLineAsync($"{queued} user(s) queued. The running identity-api publishes them at its configured rate.");
            return ExitOk;
        }
        catch (NpgsqlException ex)
        {
            // Chỉ tên kiểu lỗi: message của Npgsql có thể nêu host / tên database.
            await output.WriteLineAsync($"Database error ({ex.GetType().Name}). Is postgres running?");
            return ExitError;
        }
    }
}
