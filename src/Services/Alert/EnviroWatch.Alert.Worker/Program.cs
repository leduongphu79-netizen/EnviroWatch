using EnviroWatch.Alert.Worker.Data;
using EnviroWatch.Common.Logging;
using MassTransit;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.UseEnviroWatchSerilog();

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=alert_db;Username=postgres;Password=postgres";

builder.Services.AddDbContext<AlertDbContext>(opt => opt.UseNpgsql(connectionString));

builder.Services.AddMassTransit(x =>
{
    x.UsingRabbitMq((ctx, cfg) =>
    {
        var rhost = builder.Configuration["RabbitMq:Host"] ?? "localhost";
        var user = builder.Configuration["RabbitMq:Username"] ?? "guest";
        var pass = builder.Configuration["RabbitMq:Password"] ?? "guest";
        cfg.Host(rhost, "/", h =>
        {
            h.Username(user);
            h.Password(pass);
        });
    });
});

var host = builder.Build();

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AlertDbContext>();
    await db.Database.EnsureCreatedAsync();
}

await host.RunAsync();
