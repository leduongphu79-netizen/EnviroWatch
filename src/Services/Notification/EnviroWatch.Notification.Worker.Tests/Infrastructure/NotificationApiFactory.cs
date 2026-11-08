using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain.Inbox;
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
using Serilog.Core;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>
/// Host thật của Program.cs ở môi trường <c>Production</c>, nhưng: database là database test truyền vào (BẮT BUỘC, không có đường nào rơi về
/// <c>notification_db</c> của <c>appsettings.json</c> — bài học N17), bus in-memory (không RabbitMQ), không sweeper.
/// Không truyền <paramref name="signingKey"/> = API tắt.
/// </summary>
public sealed class NotificationApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly string? _signingKey;
    private readonly IInboxStore? _inbox;
    private readonly TimeProvider? _time;
    private readonly ILogEventSink? _logs;
    private readonly IReadOnlyDictionary<string, string?> _settings;

    public NotificationApiFactory(
        string connectionString,
        string? signingKey = null,
        IInboxStore? inbox = null,
        TimeProvider? time = null,
        ILogEventSink? logs = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        _connectionString = connectionString;
        _signingKey = signingKey;
        _inbox = inbox;
        _time = time;
        _logs = logs;
        _settings = settings ?? new Dictionary<string, string?>();
    }

    /// <summary>Thứ tự <see cref="IHostedService"/> mà Program.cs đăng ký, chụp TRƯỚC khi test thay đổi gì.</summary>
    public IReadOnlyList<string> RegisteredHostedServices { get; private set; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Jwt:SigningKey", _signingKey ?? string.Empty);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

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

            if (_inbox is not null)
            {
                services.RemoveAll<IInboxStore>();
                services.AddSingleton(_inbox);
            }

            if (_time is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(_time);
            }

            if (_logs is not null)
            {
                services.AddSingleton(_logs);
            }

            // Thay transport RabbitMQ bằng in-memory: test không có đường nào chạm vhost "/".
            services.AddMassTransitTestHarness();
        });
    }
}
