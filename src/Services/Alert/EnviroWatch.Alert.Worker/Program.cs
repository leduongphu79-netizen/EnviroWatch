using EnviroWatch.Alert.Worker.Data;
using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Alert.Worker.Messaging;
using EnviroWatch.Common.Hosting;
using EnviroWatch.Common.Logging;
using EnviroWatch.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.UseEnviroWatchSerilog();

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=alert_db;Username=postgres;Password=postgres";

builder.Services.AddDbContext<AlertDbContext>(opt => opt.UseNpgsql(connectionString));

builder.Services.Configure<AlertOptions>(builder.Configuration.GetSection(AlertOptions.SectionName));

// ---- lõi xử lý (thuần, không biết gì về RabbitMQ) ----
builder.Services.AddSingleton<IAlertEvaluator>(_ => new AlertEvaluator());
builder.Services.AddScoped<IActiveAlertStore, EfActiveAlertStore>();
builder.Services.AddScoped<IRegionReadingStore, EfRegionReadingStore>();
builder.Services.AddScoped<IAlertHistoryStore, EfAlertHistoryStore>();
builder.Services.AddScoped<IAlertSink, MassTransitAlertSink>();
builder.Services.AddScoped<AlertStateTracker>();
builder.Services.AddScoped<AlertProcessingService>();

// ---- messaging ----
builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<MeasurementRecordedConsumer>();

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

        cfg.ReceiveEndpoint("alert-measurement-recorded", e =>
        {
            // Mỗi region phải được xử lý tuần tự, nếu không hai số đo tới song song có thể
            // làm alert chập chờn (raise/resolve liên tục). Partition theo RegionId.
            e.ConcurrentMessageLimit = 8;
            e.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(2)));

            e.ConfigureConsumer<MeasurementRecordedConsumer>(ctx, c =>
                c.Message<MeasurementRecorded>(m => m.UsePartitioner(8, p => p.Message.RegionId)));
        });
    });
});

var host = builder.Build();

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AlertDbContext>();
    var log = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    if (!await DatabaseBootstrap.TryRunAsync(ct => AlertDbBootstrapper.EnsureSchemaAsync(db, ct), connectionString, log))
    {
        Environment.ExitCode = 1;
        return;
    }
}

await host.RunAsync();
