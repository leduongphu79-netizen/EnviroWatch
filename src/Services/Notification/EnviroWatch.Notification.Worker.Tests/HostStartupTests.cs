using System.Net;
using System.Text.Json;
using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Chuyển Generic Host sang WebApplication không được đổi thứ tự khởi động (docs/notification-api-design.md §5.1).</summary>
[Collection("postgres")]
public sealed class HostStartupTests
{
    private readonly PostgresTestDatabase _db;

    public HostStartupTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    [Fact]
    public void Sweeper_is_registered_before_the_bus_and_kestrel_starts_last()
    {
        using var factory = new NotificationApiFactory(_db.ConnectionString);
        _ = factory.Server;

        var registered = factory.RegisteredHostedServices.ToList();
        var sweeper = registered.IndexOf("RetrySweeperService");
        var bus = registered.FindIndex(n => n.Contains("MassTransit", StringComparison.Ordinal) || n.Contains("Bus", StringComparison.Ordinal));
        Assert.True(sweeper >= 0, string.Join(", ", registered));
        Assert.True(bus > sweeper, string.Join(", ", registered));

        // Host stop theo thứ tự ngược: Kestrel dừng nhận request trước khi bus và sweeper dừng.
        var running = factory.Services.GetServices<IHostedService>().Select(s => s.GetType().Name).ToList();
        Assert.Equal("GenericWebHostService", running[^1]);
    }

    [Fact]
    public async Task Health_and_root_answer_without_a_token()
    {
        using var factory = new NotificationApiFactory(_db.ConnectionString);
        var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using (var doc = JsonDocument.Parse(await health.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Healthy", doc.RootElement.GetProperty("status").GetString());
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    /// <summary>WebApplication tự chèn UseAuthentication: khóa rỗng + Bearer bất kỳ không được làm hỏng /health.</summary>
    [Fact]
    public async Task With_the_api_off_a_bearer_token_on_health_is_harmless()
    {
        using var factory = new NotificationApiFactory(_db.ConnectionString);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer not.a.token");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    /// <summary>
    /// Ghi lại sự thật về WebApplicationFactory: khối bootstrap / seed sau <c>Build()</c> CÓ chạy trong test host — vì vậy factory bắt buộc trỏ vào
    /// database test (N17). Database riêng của ca này, để xóa bảng được mà không ảnh hưởng test khác.
    /// </summary>
    [Fact]
    public async Task Bootstrap_block_after_Build_runs_under_the_test_host_on_the_test_database_only()
    {
        var own = new PostgresTestDatabase();
        await own.InitializeAsync();
        try
        {
            await own.ExecAsync("DROP TABLE notification_deliveries; DROP TABLE notifications;");
            Assert.Equal(0L, await own.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'notifications'"));

            using (var factory = new NotificationApiFactory(own.ConnectionString))
            {
                _ = factory.Server;
            }

            Assert.Equal(1L, await own.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'notifications'"));
        }
        finally
        {
            await own.DisposeAsync();
        }
    }

    [Fact]
    public void Test_factory_uses_the_test_database_and_never_the_appsettings_one()
    {
        using var factory = new NotificationApiFactory(_db.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<NpgsqlDataSource>();
        Assert.StartsWith("notification_test_", new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).Database, StringComparison.Ordinal);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        Assert.StartsWith("notification_test_", new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString()).Database, StringComparison.Ordinal);
    }
}
