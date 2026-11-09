using EnviroWatch.Common.Health;
using EnviroWatch.Common.Hosting;
using EnviroWatch.Common.Logging;
using EnviroWatch.Common.Middleware;
using EnviroWatch.Notification.Worker;
using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using EnviroWatch.Notification.Worker.Email;
using EnviroWatch.Notification.Worker.Hosting;
using EnviroWatch.Notification.Worker.Hosting.Security;
using EnviroWatch.Notification.Worker.Messaging;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

// WebApplication thay Generic Host (docs/notification-api-design.md §5.1): hosted service của ứng dụng vẫn start theo thứ tự đăng ký, Kestrel start sau cùng.
var builder = WebApplication.CreateBuilder(args);
builder.UseEnviroWatchSerilog();
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = InboxEndpoints.MaxBodyBytes;
});

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=notification_db;Username=postgres;Password=postgres";

builder.Services.AddDbContext<NotificationDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton(TimeProvider.System);

// ---- cấu hình (fail fast) ----
builder.Services.AddOptions<NotificationOptions>()
    .Bind(builder.Configuration.GetSection(NotificationOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<NotificationOptions>, NotificationOptionsValidator>();
builder.Services.AddSingleton<IValidateOptions<NotificationOptions>, RecipientOptionsValidator>();
builder.Services.AddOptions<SmtpOptions>()
    .Bind(builder.Configuration.GetSection(SmtpOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<SmtpOptions>, SmtpOptionsValidator>();

// ---- JWT (chỉ kiểm, không phát hành; design §4) ----
// Khóa và tham số đọc từ IOptions (lười, sau Build) để biết API bật hay tắt bằng cấu hình cuối cùng. WebApplication tự chèn UseAuthentication khi có scheme đăng ký,
// nên khi khóa rỗng phần cấu hình phải bỏ qua khóa: scheme vẫn tồn tại nhưng không có route nào cần nó, và /health không được phụ thuộc vào khóa.
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
builder.Services.AddSingleton<SymmetricSecurityKey>(sp => JwtSigningKeyRules.ToSecurityKey(sp.GetRequiredService<IOptions<JwtOptions>>().Value.SigningKey));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>, IServiceProvider, TimeProvider>((o, jwt, services, time) =>
    {
        if (jwt.Value.IsApiEnabled)
        {
            JwtSetup.Configure(o, jwt.Value, services.GetRequiredService<SymmetricSecurityKey>(), time);
        }
    });
builder.Services.AddAuthorization();

// ---- lõi (thuần) + hạ tầng ----
builder.Services.AddSingleton<ISubscriptionSource, PostgresSubscriptionSource>();
builder.Services.AddSingleton<ISubscriptionSyncStore, PostgresSubscriptionSyncStore>();
builder.Services.AddSingleton<INotificationStore, PostgresNotificationStore>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<DeliveryDispatcher>();
builder.Services.AddScoped<AlertNotificationService>();
builder.Services.AddScoped<RetrySweepRunner>();
builder.Services.AddSingleton<SubscriptionSeeder>();
builder.Services.AddSingleton<IInboxStore, PostgresInboxStore>();
builder.Services.AddScoped<InboxService>();
builder.Services.AddHostedService<RetrySweeperService>();

// ---- messaging ----
builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<AlertTriggeredConsumer>();
    x.AddConsumer<CompositeAlertTriggeredConsumer>();
    x.AddConsumer<SubscriptionSnapshotConsumer>();

    x.UsingRabbitMq((ctx, cfg) =>
    {
        var rhost = builder.Configuration["RabbitMq:Host"] ?? "localhost";
        var user = builder.Configuration["RabbitMq:Username"] ?? "guest";
        var pass = builder.Configuration["RabbitMq:Password"] ?? "guest";

        // Mặc định "/"; khóa này để test tiến trình thật chạy trên vhost RIÊNG (bài học N17), production không đặt.
        var vhost = builder.Configuration["RabbitMq:VirtualHost"] ?? "/";

        cfg.Host(rhost, vhost, h =>
        {
            h.Username(user);
            h.Password(pass);
        });

        cfg.ReceiveEndpoint(NotificationEndpoint.QueueName, e => NotificationEndpoint.Configure(e, ctx));
        cfg.ReceiveEndpoint(SubscriptionSyncEndpoint.QueueName, e => SubscriptionSyncEndpoint.Configure(e, ctx));
    });
});

builder.Services.AddEnviroWatchHealthChecks();

var app = builder.Build();

// Kiểm cấu hình trước mọi thứ khác: lỗi thành đúng MỘT dòng log nêu tên khóa + lý do rồi thoát mã 1, thay vì stack trace kép (cùng cách với Identity).
try
{
    app.Services.GetRequiredService<IStartupValidator>().Validate();
}
catch (OptionsValidationException ex)
{
    app.Services.GetRequiredService<ILogger<Program>>().LogCritical("Startup refused, invalid configuration: {Reason}", string.Join(" | ", ex.Failures));
    Environment.ExitCode = 1;
    return;
}

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var log = services.GetRequiredService<ILogger<Program>>();
    var options = services.GetRequiredService<IOptions<NotificationOptions>>().Value;
    var smtp = services.GetRequiredService<IOptions<SmtpOptions>>().Value;

    // Cả tạo bảng lẫn seed đều chạm DB. Lỗi thành một dòng Critical, thoát mã 1 (cùng cách với lỗi cấu hình ở trên).
    var ready = await DatabaseBootstrap.TryRunAsync(
        async ct =>
        {
            await NotificationDbBootstrapper.EnsureSchemaAsync(services.GetRequiredService<NotificationDbContext>(), ct);

            if (options.Seed.Enabled)
            {
                var changed = await services.GetRequiredService<SubscriptionSeeder>()
                    .SeedAsync(options.Seed.Subscriptions, TimeProvider.System.GetUtcNow(), ct);
                log.LogInformation(
                    "Subscription seed: {Count} configured, {Changed} inserted/updated", options.Seed.Subscriptions.Count, changed);
            }
            else
            {
                var retired = await services.GetRequiredService<SubscriptionSeeder>().RetireAsync(TimeProvider.System.GetUtcNow(), ct);
                log.LogInformation("Subscription seed disabled: {Retired} seed row(s) turned off", retired);
            }
        },
        connectionString,
        log);
    if (!ready)
    {
        Environment.ExitCode = 1;
        return;
    }

    // Không log Username/Password SMTP.
    log.LogInformation(
        "Notification worker: smtp={SmtpHost}:{SmtpPort} startTls={StartTls} auth={Auth}, cooldown={Cooldown}, " +
        "maxAttempts={MaxAttempts}, maxAge={MaxAge}, sweep={SweepInterval}",
        smtp.Host, smtp.Port, smtp.UseStartTls, string.IsNullOrEmpty(smtp.Username) ? "none" : "configured",
        options.EmailCooldown, options.Delivery.MaxAttempts, options.Delivery.MaxAge, options.RetrySweep.Interval);
}

var apiEnabled = app.Services.GetRequiredService<IOptions<JwtOptions>>().Value.IsApiEnabled;
if (!apiEnabled)
{
    app.Logger.LogWarning("Notification API disabled: Jwt:SigningKey (JWT_SIGNING_KEY) is not set; alert consumers keep running");
}

app.UseEnviroWatchExceptionHandler();
app.UseMiddleware<ApiResponseHeadersMiddleware>();
app.UseRouting();
if (apiEnabled)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

app.MapEnviroWatchHealth();
app.MapGet("/", () => Results.Ok(new { service = "notification", status = "alive" }));

if (apiEnabled)
{
    // Trên cả group: endpoint thêm sau mặc định cần đăng nhập. /health và / nằm ngoài group.
    app.MapGroup("/api/v1").RequireAuthorization().MapInboxEndpoints();
}

await app.RunAsync();

public partial class Program;
