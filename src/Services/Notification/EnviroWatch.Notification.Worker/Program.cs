using EnviroWatch.Common.Logging;
using EnviroWatch.Notification.Worker;
using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using EnviroWatch.Notification.Worker.Email;
using EnviroWatch.Notification.Worker.Hosting;
using EnviroWatch.Notification.Worker.Messaging;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);
builder.UseEnviroWatchSerilog();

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

// ---- lõi (thuần) + hạ tầng ----
builder.Services.AddSingleton<ISubscriptionSource, PostgresSubscriptionSource>();
builder.Services.AddSingleton<ISubscriptionSyncStore, PostgresSubscriptionSyncStore>();
builder.Services.AddSingleton<INotificationStore, PostgresNotificationStore>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<DeliveryDispatcher>();
builder.Services.AddScoped<AlertNotificationService>();
builder.Services.AddScoped<RetrySweepRunner>();
builder.Services.AddSingleton<SubscriptionSeeder>();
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

        cfg.Host(rhost, "/", h =>
        {
            h.Username(user);
            h.Password(pass);
        });

        cfg.ReceiveEndpoint(NotificationEndpoint.QueueName, e => NotificationEndpoint.Configure(e, ctx));
        cfg.ReceiveEndpoint(SubscriptionSyncEndpoint.QueueName, e => SubscriptionSyncEndpoint.Configure(e, ctx));
    });
});

var host = builder.Build();

// Kiểm cấu hình trước mọi thứ khác: lỗi thành đúng MỘT dòng log nêu tên khóa + lý do rồi thoát mã 1, thay vì stack trace kép (cùng cách với Identity).
try
{
    host.Services.GetRequiredService<IStartupValidator>().Validate();
}
catch (OptionsValidationException ex)
{
    host.Services.GetRequiredService<ILogger<Program>>().LogCritical("Startup refused, invalid configuration: {Reason}", string.Join(" | ", ex.Failures));
    Environment.ExitCode = 1;
    return;
}

using (var scope = host.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var log = services.GetRequiredService<ILogger<Program>>();
    var options = services.GetRequiredService<IOptions<NotificationOptions>>().Value;
    var smtp = services.GetRequiredService<IOptions<SmtpOptions>>().Value;

    await NotificationDbBootstrapper.EnsureSchemaAsync(services.GetRequiredService<NotificationDbContext>());

    if (options.Seed.Enabled)
    {
        var changed = await services.GetRequiredService<SubscriptionSeeder>()
            .SeedAsync(options.Seed.Subscriptions, TimeProvider.System.GetUtcNow(), CancellationToken.None);
        log.LogInformation(
            "Subscription seed: {Count} configured, {Changed} inserted/updated", options.Seed.Subscriptions.Count, changed);
    }
    else
    {
        var retired = await services.GetRequiredService<SubscriptionSeeder>().RetireAsync(TimeProvider.System.GetUtcNow(), CancellationToken.None);
        log.LogInformation("Subscription seed disabled: {Retired} seed row(s) turned off", retired);
    }

    // Không log Username/Password SMTP.
    log.LogInformation(
        "Notification worker: smtp={SmtpHost}:{SmtpPort} startTls={StartTls} auth={Auth}, cooldown={Cooldown}, " +
        "maxAttempts={MaxAttempts}, maxAge={MaxAge}, sweep={SweepInterval}",
        smtp.Host, smtp.Port, smtp.UseStartTls, string.IsNullOrEmpty(smtp.Username) ? "none" : "configured",
        options.EmailCooldown, options.Delivery.MaxAttempts, options.Delivery.MaxAge, options.RetrySweep.Interval);
}

await host.RunAsync();
