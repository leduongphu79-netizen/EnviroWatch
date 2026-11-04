using EnviroWatch.Common.Logging;
using EnviroWatch.Ingestion.Worker.Hosting;
using MassTransit;

// --smoke <slug>: gọi API thật một lần cho một region rồi thoát (không RabbitMQ, không publish).
var smokeIndex = Array.IndexOf(args, "--smoke");
var smokeSlug = smokeIndex >= 0 ? args.ElementAtOrDefault(smokeIndex + 1) ?? "hanoi" : null;

var builder = Host.CreateApplicationBuilder(args);

if (smokeSlug is not null)
{
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Ingestion:Mode"] = "Live",
        // hiện giờ quan trắc / đơn vị / trạm WAQI để đối chiếu
        ["Serilog:MinimumLevel:Override:EnviroWatch.Ingestion.Worker"] = "Debug",
        ["Logging:LogLevel:EnviroWatch.Ingestion.Worker"] = "Debug",
    });
}

builder.UseEnviroWatchSerilog();
builder.Services.AddIngestionCore(builder.Configuration);

if (smokeSlug is not null)
{
    using var smokeHost = builder.Build();
    return await SmokeRunner.RunAsync(smokeHost.Services, smokeSlug, Console.Out, CancellationToken.None);
}

builder.Services.AddIngestionWorker();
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
await host.RunAsync();
return 0;
