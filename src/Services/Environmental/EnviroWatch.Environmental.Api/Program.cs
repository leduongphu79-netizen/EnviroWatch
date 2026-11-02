using EnviroWatch.Common.Health;
using EnviroWatch.Common.Logging;
using EnviroWatch.Common.Middleware;
using EnviroWatch.Environmental.Api.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.UseEnviroWatchSerilog();

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=environmental_db;Username=postgres;Password=postgres";

builder.Services.AddDbContext<EnvironmentalDbContext>(opt => opt.UseNpgsql(connectionString));

builder.Services.AddMassTransit(x =>
{
    x.UsingRabbitMq((ctx, cfg) =>
    {
        var host = builder.Configuration["RabbitMq:Host"] ?? "localhost";
        var user = builder.Configuration["RabbitMq:Username"] ?? "guest";
        var pass = builder.Configuration["RabbitMq:Password"] ?? "guest";
        cfg.Host(host, "/", h =>
        {
            h.Username(user);
            h.Password(pass);
        });
    });
});

builder.Services.AddEnviroWatchHealthChecks();

var app = builder.Build();
app.UseEnviroWatchExceptionHandler();
app.MapEnviroWatchHealth();

app.MapGet("/", () => Results.Ok(new { service = "environmental", status = "alive" }));

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<EnvironmentalDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.Run();

public partial class Program;
