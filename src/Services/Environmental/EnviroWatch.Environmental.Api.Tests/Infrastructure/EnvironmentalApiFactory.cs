using EnviroWatch.Environmental.Api.Data;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Hosting;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace EnviroWatch.Environmental.Api.Tests.Infrastructure;

/// <summary>
/// Host thật của Program.cs (cùng pipeline, middleware, route) nhưng: môi trường <c>Production</c> (để không có trang
/// lỗi developer), store thay được, đồng hồ cố định, bỏ bootstrapper (không chạm DB), bus in-memory (không RabbitMQ).
/// </summary>
public sealed class EnvironmentalApiFactory : WebApplicationFactory<Program>
{
    public const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1";

    public EnvironmentalApiFactory(IReadingStore? store = null, TimeProvider? time = null)
    {
        Store = store ?? new InMemoryReadingStore();
        Time = time ?? new ManualTimeProvider(TestData.Now);
    }

    public IReadingStore Store { get; }

    public TimeProvider Time { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IReadingStore>();
            services.AddSingleton(Store);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton(Time);

            var bootstrap = services.Single(d => d.ImplementationType == typeof(SchemaBootstrapService));
            services.Remove(bootstrap);

            // Đích không tồn tại thay cho chuỗi kết nối của appsettings.json: test không có đường nào chạm environmental_db.
            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(_ => NpgsqlDataSource.Create(UnreachableDatabase));
            services.AddDbContext<EnvironmentalDbContext>(o => o.UseNpgsql(UnreachableDatabase));

            // Thay transport RabbitMQ bằng in-memory (theo hướng dẫn testing của MassTransit 8).
            services.AddMassTransitTestHarness();
        });
    }
}
