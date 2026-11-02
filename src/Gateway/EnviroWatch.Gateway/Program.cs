using EnviroWatch.Common.Health;
using EnviroWatch.Common.Logging;
using EnviroWatch.Common.Middleware;

var builder = WebApplication.CreateBuilder(args);
builder.UseEnviroWatchSerilog();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

builder.Services.AddEnviroWatchHealthChecks();

var app = builder.Build();
app.UseEnviroWatchExceptionHandler();
app.MapEnviroWatchHealth();

app.MapGet("/", () => Results.Ok(new { service = "gateway", status = "alive" }));

app.MapReverseProxy();

app.Run();

public partial class Program;
