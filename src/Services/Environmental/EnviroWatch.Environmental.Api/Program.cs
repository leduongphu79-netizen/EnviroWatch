using EnviroWatch.Common.Health;
using EnviroWatch.Common.Hosting;
using EnviroWatch.Common.Logging;
using EnviroWatch.Common.Middleware;
using EnviroWatch.Environmental.Api;
using EnviroWatch.Environmental.Api.Data;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Hosting;
using EnviroWatch.Environmental.Api.Messaging;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.UseEnviroWatchSerilog();

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=environmental_db;Username=postgres;Password=postgres";

// EF chỉ còn để bootstrapper giữ bảng Phase 0; mọi truy vấn dữ liệu đi qua Npgsql trực tiếp (design §9.3).
builder.Services.AddDbContext<EnvironmentalDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddOptions<EnvironmentalOptions>()
    .Bind(builder.Configuration.GetSection(EnvironmentalOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<EnvironmentalOptions>, EnvironmentalOptionsValidator>();

// ---- lõi (thuần) + hạ tầng ----
builder.Services.AddSingleton<IReadingStore, PostgresReadingStore>();
builder.Services.AddScoped<MeasurementRecorder>();
builder.Services.AddScoped<ReadingQueryService>();

// Đăng ký TRƯỚC AddMassTransit: hosted service start theo thứ tự đăng ký, nên bảng có trước khi bus nhận message.
builder.Services.AddHostedService<SchemaBootstrapService>();

// ---- messaging ----
builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<MeasurementRecordedConsumer>();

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

        cfg.ReceiveEndpoint(EnvironmentalEndpoint.QueueName, e => EnvironmentalEndpoint.Configure(e, ctx));
    });
});

builder.Services.AddEnviroWatchHealthChecks();

var app = builder.Build();
app.UseEnviroWatchExceptionHandler();
app.MapEnviroWatchHealth();

app.MapGet("/", () => Results.Ok(new { service = "environmental", status = "alive" }));

// Phase 2 bật JWT bằng một dòng ở đây: .RequireAuthorization(EnvironmentalPolicies.Read) (design §7).
// /health nằm ngoài group nên vẫn ẩn danh.
app.MapGroup("/api/v1").MapEnvironmentalEndpoints();

// Chạy TRƯỚC khi host start: ném từ hosted service thì Host tự ghi thêm ERR kèm stack trace và tiến trình chết mã 139. Test đã gỡ hosted service thì bỏ qua.
if (app.Services.GetServices<IHostedService>().OfType<SchemaBootstrapService>().FirstOrDefault() is { } schema
    && !await DatabaseBootstrap.TryRunAsync(schema.StartAsync, connectionString, app.Logger))
{
    Environment.ExitCode = 1;
    return;
}

app.Run();

public partial class Program;
