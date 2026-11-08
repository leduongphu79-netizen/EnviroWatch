using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Hosting;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>
/// Host thật của Program.cs ở môi trường <c>Production</c>, nhưng: database là database test truyền vào (BẮT BUỘC, không có đường nào rơi về
/// <c>notification_db</c> của <c>appsettings.json</c> — bài học N17), bus in-memory (không RabbitMQ), không sweeper.
/// </summary>
public sealed class NotificationApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public NotificationApiFactory(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>Thứ tự <see cref="IHostedService"/> mà Program.cs đăng ký, chụp TRƯỚC khi test thay đổi gì.</summary>
    public IReadOnlyList<string> RegisteredHostedServices { get; private set; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureTestServices(services =>
        {
            RegisteredHostedServices = services
                .Where(d => d.ServiceType == typeof(IHostedService))
                .Select(d => d.ImplementationType?.Name ?? d.ImplementationFactory?.Method.ReturnType.Name ?? "?")
                .ToList();

            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(_ => NpgsqlDataSource.Create(_connectionString));
            services.RemoveAll<DbContextOptions<NotificationDbContext>>();
            services.RemoveAll<NotificationDbContext>();
            services.AddDbContext<NotificationDbContext>(o => o.UseNpgsql(_connectionString));

            var sweeper = services.Single(d => d.ImplementationType == typeof(RetrySweeperService));
            services.Remove(sweeper);

            // Thay transport RabbitMQ bằng in-memory: test không có đường nào chạm vhost "/".
            services.AddMassTransitTestHarness();
        });
    }
}
