using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Hosting;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EnviroWatch.Environmental.Api.Tests.Infrastructure;

/// <summary>
/// Host thật của Program.cs (cùng pipeline, middleware, route) nhưng: môi trường <c>Production</c> (để không có trang
/// lỗi developer), store thay được, đồng hồ cố định, bỏ bootstrapper (không chạm DB), bus in-memory (không RabbitMQ).
/// </summary>
public sealed class EnvironmentalApiFactory : WebApplicationFactory<Program>
{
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

            // Thay transport RabbitMQ bằng in-memory (theo hướng dẫn testing của MassTransit 8).
            services.AddMassTransitTestHarness();
        });
    }
}
