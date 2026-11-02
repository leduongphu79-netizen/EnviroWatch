using EnviroWatch.Common.Logging;
using MassTransit;

var builder = Host.CreateApplicationBuilder(args);
builder.UseEnviroWatchSerilog();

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

var host2 = builder.Build();
await host2.RunAsync();
