using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>CLI <c>--republish-subscriptions</c> trên Postgres test (docs/subscription-sync-design.md §5).</summary>
[Collection("postgres")]
public class SubscriptionSyncCliTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;

    public SubscriptionSyncCliTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ExecAsync("UPDATE users SET published_version = version");

    public Task DisposeAsync() => Task.CompletedTask;

    private IConfiguration Config(string? connection = null) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = connection ?? _db.ConnectionString })
        .Build();

    private async Task<(int Code, string Output)> RunAsync(string[] args, string? connection = null)
    {
        Assert.True(SubscriptionSyncCli.TryParse(args, out var command));
        var output = new StringWriter();
        return (await SubscriptionSyncCli.RunAsync(command!, Config(connection), output, default), output.ToString());
    }

    private async Task<(UserAccount User, long Version)> PublishedUserAsync()
    {
        var store = new PostgresUserStore(_db.DataSource);
        var user = new UserAccount(Guid.NewGuid(), TestData.UniqueEmail("cli"), "Cli", "$2a$10$notarealhashnotarealhashnotarealhashnotarealhashxx",
            Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        Assert.True(await store.TryCreateAsync(user, default));
        await new PostgresSnapshotOutbox(_db.DataSource).MarkPublishedAsync(user.Id, 1, default);
        return (user, 1);
    }

    private Task<long> VersionAsync(Guid id) => _db.ScalarAsync("SELECT version FROM users WHERE id = @id", ("id", id));

    [Fact]
    public async Task Republish_raises_version_so_an_already_published_user_is_sent_with_a_newer_version()
    {
        var (user, _) = await PublishedUserAsync();

        var (code, output) = await RunAsync([SubscriptionSyncCli.Verb]);

        Assert.Equal(SubscriptionSyncCli.ExitOk, code);
        Assert.Contains("user(s) queued", output);
        Assert.DoesNotContain(user.Email, output);
        Assert.Equal(2, await VersionAsync(user.Id));
        Assert.Equal(1, await _db.ScalarAsync("SELECT published_version FROM users WHERE id = @id", ("id", user.Id))); // chưa phát: việc của publisher
        Assert.Contains(await new PostgresSnapshotOutbox(_db.DataSource).ReadPendingAsync(1000, default), p => p.UserId == user.Id && p.Version == 2);
    }

    [Fact]
    public async Task Running_twice_is_safe_and_only_raises_the_version_again()
    {
        var (user, _) = await PublishedUserAsync();

        await RunAsync([SubscriptionSyncCli.Verb]);
        await RunAsync([SubscriptionSyncCli.Verb]);

        Assert.Equal(3, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Dry_run_changes_nothing_and_reports_counts()
    {
        var (user, _) = await PublishedUserAsync();

        var (code, output) = await RunAsync([SubscriptionSyncCli.Verb, SubscriptionSyncCli.DryRunFlag]);

        Assert.Equal(SubscriptionSyncCli.ExitOk, code);
        Assert.Contains("Nothing changed", output);
        Assert.Equal(1, await VersionAsync(user.Id));
        Assert.Equal(0, await _db.ScalarAsync("SELECT count(*) FROM users WHERE published_version < version"));
    }

    [Fact]
    public async Task Unknown_extra_argument_is_a_usage_error_and_changes_nothing()
    {
        var (user, _) = await PublishedUserAsync();

        Assert.Equal(SubscriptionSyncCli.ExitUsage, (await RunAsync([SubscriptionSyncCli.Verb, "--force"])).Code);
        Assert.Equal(1, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Unreachable_database_exits_with_error_and_no_connection_details()
    {
        const string connection = "Host=127.0.0.1;Port=1;Database=secret_db_name;Username=postgres;Password=not-a-real-password;Timeout=2";

        var (code, output) = await RunAsync([SubscriptionSyncCli.Verb], connection);

        Assert.Equal(SubscriptionSyncCli.ExitError, code);
        Assert.DoesNotContain("secret_db_name", output);
        Assert.DoesNotContain("not-a-real-password", output);
    }

    [Fact]
    public void Normal_arguments_are_not_treated_as_this_command()
    {
        Assert.False(SubscriptionSyncCli.TryParse([], out _));
        Assert.False(SubscriptionSyncCli.TryParse(["--grant-admin", "a@test.invalid"], out _));
    }

    [Fact]
    public async Task Real_process_runs_without_a_signing_key_and_does_not_start_the_web_host()
    {
        var (user, _) = await PublishedUserAsync();

        var (exit, output) = await IdentityProcess.RunAsync(
            [SubscriptionSyncCli.Verb],
            new Dictionary<string, string?> { ["ConnectionStrings__Default"] = _db.ConnectionString });

        Assert.True(exit == 0, $"exit {exit}: {output}");
        Assert.DoesNotContain("SigningKey", output);
        Assert.Equal(2, await VersionAsync(user.Id));
    }
}
