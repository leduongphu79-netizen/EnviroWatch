using EnviroWatch.Environmental.Api.Data;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>Host thật của test không được rơi về <c>appsettings.json</c>, nơi trỏ vào environmental_db và vhost "/" của máy dev.</summary>
public sealed class FactoryIsolationTests
{
    [Fact]
    public void Test_host_has_no_route_to_the_default_database_or_broker()
    {
        using var factory = new EnvironmentalApiFactory();
        _ = factory.CreateClient();
        using var scope = factory.Services.CreateScope();

        Assert.Contains("Port=1", scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>().ConnectionString);
        Assert.Contains("Port=1", scope.ServiceProvider.GetRequiredService<EnvironmentalDbContext>().Database.GetConnectionString());
        Assert.Equal("loopback", scope.ServiceProvider.GetRequiredService<IBus>().Address.Scheme);
        Assert.Same(factory.Store, scope.ServiceProvider.GetRequiredService<IReadingStore>());
    }
}
