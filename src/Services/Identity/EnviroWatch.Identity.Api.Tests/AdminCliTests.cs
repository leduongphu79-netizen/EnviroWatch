using System.Diagnostics;
using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// CLI <c>--grant-admin</c> / <c>--revoke-admin</c> trên Postgres test. Yêu cầu §18: lệnh KHÔNG đòi <c>Jwt:SigningKey</c>, chỉ cần DB —
/// kiểm cả trong tiến trình (cấu hình không có khóa) lẫn bằng TIẾN TRÌNH THẬT chạy <c>EnviroWatch.Identity.Api.dll</c> với biến môi
/// trường khóa bị xóa.
/// </summary>
[Collection("postgres")]
public class AdminCliTests
{
    private readonly PostgresTestDatabase _db;

    public AdminCliTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    private IConfiguration ConfigWithoutSigningKey() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = _db.ConnectionString })
        .Build();

    private async Task<UserAccount> CreateUserAsync(string email)
    {
        var store = new PostgresUserStore(_db.DataSource);
        var user = new UserAccount(Guid.NewGuid(), email, "Cli User", "$2a$10$notarealhashnotarealhashnotarealhashnotarealhashxx",
            Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        Assert.True(await store.TryCreateAsync(user, default));
        return user;
    }

    private async Task<(int Code, string Output)> RunAsync(params string[] args)
    {
        Assert.True(AdminCli.TryParse(args, out var command));
        var output = new StringWriter();
        var code = await AdminCli.RunAsync(command!, ConfigWithoutSigningKey(), output, new ManualTimeProvider(TestData.Now), default);
        return (code, output.ToString());
    }

    [Fact]
    public async Task Grant_then_revoke_admin_without_any_signing_key_configured()
    {
        var email = TestData.UniqueEmail("cli");
        var user = await CreateUserAsync(email);
        var store = new PostgresUserStore(_db.DataSource);

        var (code, output) = await RunAsync("--grant-admin", email.ToUpperInvariant());
        Assert.Equal(AdminCli.ExitOk, code);
        Assert.DoesNotContain(email, output);
        Assert.Contains(EnviroWatch.Identity.Api.Domain.Security.EmailMask.Mask(email), output);
        var granted = await store.FindByIdAsync(user.Id, default);
        Assert.Equal((Roles.Admin, 1), (granted!.Role, granted.TokenVersion));

        Assert.Equal(AdminCli.ExitOk, (await RunAsync("--grant-admin", email)).Code); // idempotent
        Assert.Equal(1, (await store.FindByIdAsync(user.Id, default))!.TokenVersion);

        Assert.Equal(AdminCli.ExitOk, (await RunAsync("--revoke-admin", email)).Code);
        Assert.Equal((Roles.User, 2), ((await store.FindByIdAsync(user.Id, default))!.Role, (await store.FindByIdAsync(user.Id, default))!.TokenVersion));
    }

    [Fact]
    public async Task Unknown_or_invalid_email_fails_with_the_right_exit_code()
    {
        Assert.Equal(AdminCli.ExitNotFound, (await RunAsync("--grant-admin", TestData.UniqueEmail("nobody"))).Code);
        Assert.Equal(AdminCli.ExitUsage, (await RunAsync("--grant-admin")).Code);
        Assert.Equal(AdminCli.ExitUsage, (await RunAsync("--grant-admin", "not-an-email")).Code);
    }

    [Fact]
    public void Normal_arguments_are_not_treated_as_a_cli_command()
    {
        Assert.False(AdminCli.TryParse([], out _));
        Assert.False(AdminCli.TryParse(["--urls", "http://+:8080"], out _));
    }

    [Fact]
    public async Task Real_process_grants_admin_with_the_signing_key_removed_from_the_environment()
    {
        var email = TestData.UniqueEmail("proc");
        var user = await CreateUserAsync(email);

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "EnviroWatch.Identity.Api.dll"));
        start.ArgumentList.Add("--grant-admin");
        start.ArgumentList.Add(email);
        start.Environment["ConnectionStrings__Default"] = _db.ConnectionString;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment.Remove("Jwt__SigningKey");
        start.Environment.Remove("JWT_SIGNING_KEY");

        using var process = Process.Start(start)!;
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        Assert.True(process.ExitCode == 0, $"exit {process.ExitCode}: {stdout} {stderr}");
        Assert.DoesNotContain("SigningKey", stdout + stderr);
        Assert.Equal(Roles.Admin, (await new PostgresUserStore(_db.DataSource).FindByIdAsync(user.Id, default))!.Role);
    }
}
