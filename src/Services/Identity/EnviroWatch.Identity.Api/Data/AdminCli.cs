using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

/// <summary>
/// Cấp / thu quyền admin cho tài khoản ĐÃ ĐĂNG KÝ (design §7.2):
/// <c>docker compose run --rm --no-deps identity-api --grant-admin &lt;email&gt;</c> (cần <c>postgres</c> đang chạy).
/// </summary>
/// <remarks>
/// Không có mật khẩu nào đi qua biến môi trường, code hay log: người đó tự đặt mật khẩu khi đăng ký qua API.
/// CHỈ cần chuỗi kết nối — không đọc, không kiểm <c>Jwt:SigningKey</c> (yêu cầu bổ sung ở §18), để admin đầu tiên tạo được
/// trước khi chủ dự án đặt khóa, và để lệnh không bao giờ chạm tới bí mật. Đổi vai trò tăng <c>token_version</c>, nên token cũ
/// của người đó hết dùng ở Identity ngay.
/// </remarks>
public static class AdminCli
{
    public const string GrantVerb = "--grant-admin";
    public const string RevokeVerb = "--revoke-admin";

    public const int ExitOk = 0;
    public const int ExitError = 1;
    public const int ExitUsage = 2;
    public const int ExitNotFound = 3;

    public sealed record Command(string Verb, string? Email);

    /// <summary><c>true</c> nếu args là lệnh CLI (kể cả thiếu email — khi đó <see cref="RunAsync"/> trả mã usage).</summary>
    public static bool TryParse(string[] args, out Command? command)
    {
        command = null;
        var index = Array.FindIndex(args, a => a is GrantVerb or RevokeVerb);
        if (index < 0)
        {
            return false;
        }

        command = new Command(args[index], args.ElementAtOrDefault(index + 1));
        return true;
    }

    /// <summary>Cấu hình tối thiểu: appsettings + biến môi trường. Cố ý không đăng ký JwtOptions hay validator nào.</summary>
    public static IConfiguration LoadConfiguration()
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
    }

    public static async Task<int> RunAsync(Command command, IConfiguration configuration, TextWriter output, TimeProvider time, CancellationToken ct)
    {
        if (!EmailAddressRules.TryNormalize(command.Email, out var email))
        {
            await output.WriteLineAsync($"Usage: {GrantVerb} <email> | {RevokeVerb} <email>  (email must be a valid, registered address)");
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

            // Lệnh có thể chạy trước lần khởi động đầu tiên của service: tạo schema nếu chưa có (idempotent).
            var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options;
            await using (var db = new IdentityDbContext(options))
            {
                await IdentityDbBootstrapper.EnsureSchemaAsync(db, ct);
            }

            var users = new PostgresUserStore(dataSource);
            var user = await users.FindByEmailAsync(email, ct);
            if (user is null)
            {
                await output.WriteLineAsync($"No registered account for {EmailMask.Mask(email)}. Register through the API first.");
                return ExitNotFound;
            }

            var grant = command.Verb == GrantVerb;
            if (!grant && user.Role != Roles.Admin)
            {
                await output.WriteLineAsync($"{EmailMask.Mask(email)} (user {user.Id}) is not an admin; nothing changed.");
                return ExitOk;
            }

            var target = grant ? Roles.Admin : Roles.User;
            if (user.Role == target)
            {
                await output.WriteLineAsync($"{EmailMask.Mask(email)} (user {user.Id}) is already {target}; nothing changed.");
                return ExitOk;
            }

            await users.SetRoleAsync(user.Id, target, time.GetUtcNow(), ct);
            var status = user.IsActive ? string.Empty : " Note: the account is disabled.";
            await output.WriteLineAsync($"{EmailMask.Mask(email)} (user {user.Id}): role {user.Role} -> {target}.{status}");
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
