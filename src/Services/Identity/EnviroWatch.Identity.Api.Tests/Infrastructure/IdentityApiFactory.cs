using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Hosting;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>
/// Host thật của Program.cs (cùng pipeline, auth, policy, rate limiter, route) nhưng: môi trường <c>Production</c>, khóa ký ngẫu nhiên
/// qua cấu hình, work factor 10 cho nhanh (giá trị production 12 được kiểm riêng ở <c>OptionsTests</c>), store thay được, đồng hồ điều
/// khiển, bỏ bootstrapper / maintenance (không chạm DB), bus in-memory (không RabbitMQ).
/// </summary>
public sealed class IdentityApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings;
    private readonly CapturingLoggerProvider? _logs;
    private readonly IUserStore _users;
    private readonly IRefreshTokenStore _refreshTokens;
    private readonly ILoginThrottleStore _throttle;
    private readonly ISubscriptionStore _subscriptions;
    private readonly IApiKeyStore _apiKeys;

    public IdentityApiFactory(
        InMemoryIdentityStore? store = null,
        ManualTimeProvider? time = null,
        IDictionary<string, string?>? settings = null,
        CapturingLoggerProvider? logs = null,
        (IUserStore, IRefreshTokenStore, ILoginThrottleStore, ISubscriptionStore)? stores = null,
        IApiKeyStore? apiKeys = null)
    {
        Store = store ?? new InMemoryIdentityStore();
        (_users, _refreshTokens, _throttle, _subscriptions) = stores ?? (Store, Store, Store, Store);
        _apiKeys = apiKeys ?? Store;
        Time = time ?? new ManualTimeProvider(TestData.Now);
        SigningKey = TestData.NewSigningKey();
        _logs = logs;
        _settings = new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = SigningKey,
            ["Identity:Password:WorkFactor"] = "10",
        };

        foreach (var (k, v) in settings ?? new Dictionary<string, string?>())
        {
            _settings[k] = v;
        }
    }

    public InMemoryIdentityStore Store { get; }

    public ManualTimeProvider Time { get; }

    public string SigningKey { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            Replace(services, _users);
            Replace(services, _refreshTokens);
            Replace(services, _throttle);
            Replace(services, _subscriptions);
            Replace(services, _apiKeys);
            services.RemoveAll<ISnapshotOutbox>();
            services.AddSingleton<ISnapshotOutbox>(Store);

            // Đích không tồn tại thay cho chuỗi kết nối của appsettings.json: test không có đường nào chạm identity_db.
            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(_ => NpgsqlDataSource.Create(TestData.UnreachableDatabase));
            services.AddDbContext<IdentityDbContext>(o => o.UseNpgsql(TestData.UnreachableDatabase));

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);

            foreach (var hosted in services.Where(d =>
                         d.ImplementationType == typeof(SchemaBootstrapService)
                         || d.ImplementationType == typeof(MaintenanceService)
                         || d.ImplementationType == typeof(SubscriptionSnapshotPublisherService)).ToList())
            {
                services.Remove(hosted);
            }

            services.AddMassTransitTestHarness();

            if (_logs is not null)
            {
                // Serilog thay ILoggerFactory; thay lại bằng factory ghi mọi mức (Trace) để test rò rỉ thấy cả log của ASP.NET / JwtBearer.
                services.RemoveAll<ILoggerFactory>();
                services.AddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(b => b.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace)));
            }
        });
    }

    private static void Replace<T>(IServiceCollection services, T instance) where T : class
    {
        services.RemoveAll<T>();
        services.AddSingleton(instance);
    }
}
