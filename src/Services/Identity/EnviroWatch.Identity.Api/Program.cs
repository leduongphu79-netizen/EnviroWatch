using System.Threading.RateLimiting;
using EnviroWatch.Common.Health;
using EnviroWatch.Common.Hosting;
using EnviroWatch.Common.Logging;
using EnviroWatch.Common.Middleware;
using EnviroWatch.Identity.Api;
using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Admin;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Domain.Security;
using EnviroWatch.Identity.Api.Domain.Subscriptions;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Hosting;
using EnviroWatch.Identity.Api.Hosting.Security;
using EnviroWatch.Identity.Api.Messaging;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

// --grant-admin / --revoke-admin <email>: chạy TRƯỚC web host, chỉ cần chuỗi kết nối — không đăng ký, không đọc Jwt:SigningKey
// (design §7.2, yêu cầu bổ sung §18).
if (AdminCli.TryParse(args, out var adminCommand))
{
    Environment.ExitCode = await AdminCli.RunAsync(adminCommand!, AdminCli.LoadConfiguration(), Console.Out, TimeProvider.System, CancellationToken.None);
    return;
}

// --republish-subscriptions: cùng khuôn, chỉ ghi DB; publisher của service đang chạy lo phần gửi (docs/subscription-sync-design.md §5).
if (SubscriptionSyncCli.TryParse(args, out var syncCommand))
{
    Environment.ExitCode = await SubscriptionSyncCli.RunAsync(syncCommand!, AdminCli.LoadConfiguration(), Console.Out, CancellationToken.None);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.UseEnviroWatchSerilog();

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=identity_db;Username=postgres;Password=postgres";

// EF chỉ còn để bootstrapper giữ bảng Phase 0; mọi truy vấn đi qua Npgsql trực tiếp (design §3.3).
builder.Services.AddDbContext<IdentityDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton(TimeProvider.System);

// ---- cấu hình (fail fast lúc khởi động: khóa ký rỗng / placeholder / ngắn thì service không chạy) ----
builder.Services.AddOptions<IdentityServiceOptions>().Bind(builder.Configuration.GetSection(IdentityServiceOptions.SectionName)).ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<IdentityServiceOptions>, IdentityServiceOptionsValidator>();
builder.Services.AddOptions<JwtOptions>().Bind(builder.Configuration.GetSection(JwtOptions.SectionName)).ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
// Khóa nội bộ cho introspect API key của Gateway (docs/gateway-design.md §8.2). Rỗng = Tầng 2 tắt; đặt mà yếu / trùng khóa JWT = không khởi động.
builder.Services.AddOptions<InternalApiOptions>().Bind(builder.Configuration.GetSection(InternalApiOptions.SectionName)).ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<InternalApiOptions>, InternalApiOptionsValidator>();

// ---- lưu trữ ----
builder.Services.AddSingleton<IUserStore, PostgresUserStore>();
builder.Services.AddSingleton<IRefreshTokenStore, PostgresRefreshTokenStore>();
builder.Services.AddSingleton<ILoginThrottleStore, PostgresLoginThrottleStore>();
builder.Services.AddSingleton<ISubscriptionStore, PostgresSubscriptionStore>();
builder.Services.AddSingleton<IApiKeyStore, PostgresApiKeyStore>();
builder.Services.AddSingleton<ISnapshotOutbox, PostgresSnapshotOutbox>();

// ---- bảo mật ----
builder.Services.AddSingleton<IPasswordHasher, BCryptPasswordHasher>();
builder.Services.AddSingleton(sp => JwtSigningKey.From(sp.GetRequiredService<IOptions<JwtOptions>>()));
builder.Services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();
builder.Services.AddSingleton<ISecretGenerator, RandomSecretGenerator>();

// ---- lõi ----
builder.Services.AddSingleton<AccountService>();
builder.Services.AddSingleton<SubscriptionService>();
builder.Services.AddSingleton<AdminService>();
builder.Services.AddSingleton<ApiKeyService>();
builder.Services.AddSingleton<ISnapshotPublisher, MassTransitSnapshotPublisher>();
builder.Services.AddSingleton<SnapshotPublishRunner>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>, JwtSigningKey, TimeProvider>((o, jwt, key, time) => JwtSetup.Configure(o, jwt.Value, key, time));

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(IdentityPolicies.User, p => p.RequireAuthenticatedUser())
    .AddPolicy(IdentityPolicies.Developer, p => p.RequireAuthenticatedUser().RequireRole(Roles.Developer, Roles.Admin))
    .AddPolicy(IdentityPolicies.Admin, p => p.RequireAuthenticatedUser().RequireRole(Roles.Admin));

// BCrypt cost 12 là mục tiêu DoS CPU: tối đa 4 phép băm cùng lúc, 16 chờ, còn lại 429 (design §5.3). Theo IP: Phase 3 ở Gateway.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddConcurrencyLimiter(IdentityPolicies.PasswordHashing, c =>
    {
        c.PermitLimit = 4;
        c.QueueLimit = 16;
        c.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
    o.OnRejected = (ctx, _) => new ValueTask(ProblemResults.For(IdentityError.TooManyAttempts, ctx.HttpContext).ExecuteAsync(ctx.HttpContext));
});

// Đăng ký TRƯỚC AddMassTransit: hosted service start theo thứ tự đăng ký.
builder.Services.AddHostedService<SchemaBootstrapService>();
builder.Services.AddHostedService<MaintenanceService>();

// Bus không consumer; chỉ publisher nền dùng để phát snapshot subscription (docs/subscription-sync-design.md §2).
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

            // Tường minh, không dựa vào mặc định: đánh dấu "đã phát" chỉ đúng khi broker đã xác nhận.
            h.PublisherConfirmation = true;
        });
    });
});

// Đăng ký SAU AddMassTransit: hosted service start theo thứ tự, bus đã khởi động khi lượt đầu chạy.
builder.Services.AddHostedService<SubscriptionSnapshotPublisherService>();

builder.Services.AddEnviroWatchHealthChecks();

var app = builder.Build();

// Kiểm cấu hình TRƯỚC khi host start: lỗi (khóa ký rỗng / placeholder / ngắn...) thành đúng MỘT dòng log nêu tên khóa + lý do (không
// bao giờ giá trị) rồi thoát mã 1. Để host tự ném thì runtime in hai lần stack trace và tiến trình chết bằng tín hiệu (mã 139 trong
// container, đã thấy ở Bước 3a). ValidateOnStart vẫn giữ: WebApplicationFactory dừng entry point ngay sau Build nên test dựa vào nó.
try
{
    app.Services.GetRequiredService<IStartupValidator>().Validate();
}
catch (OptionsValidationException ex)
{
    app.Logger.LogCritical("Startup refused, invalid configuration: {Reason}", string.Join(" | ", ex.Failures));
    Environment.ExitCode = 1;
    return;
}

app.UseEnviroWatchExceptionHandler();
app.MapEnviroWatchHealth();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/", () => Results.Ok(new { service = "identity", status = "alive" }));

// /health nằm ngoài group nên vẫn ẩn danh.
var v1 = app.MapGroup("/api/v1");
v1.MapAuthEndpoints();
v1.MapRuleEndpoints();
var me = v1.MapGroup("/me").RequireAuthorization(IdentityPolicies.User);
me.MapMeEndpoints();

// Tầng 2: policy developer CỘNG THÊM vào policy user của group /me.
me.MapGroup("/api-keys").RequireAuthorization(IdentityPolicies.Developer).MapApiKeyEndpoints();
v1.MapGroup("/admin").RequireAuthorization(IdentityPolicies.Admin).MapAdminEndpoints();

// Endpoint NỘI BỘ ở GỐC (ngoài /api/v1, không route qua Gateway). Chỉ map khi INTERNAL_API_KEY được đặt.
var internalApi = app.Services.GetRequiredService<IOptions<InternalApiOptions>>().Value;
if (internalApi.Enabled)
{
    app.MapInternalEndpoints(internalApi);
}

// Chạy TRƯỚC khi host start: ném từ hosted service thì Host tự ghi thêm ERR kèm stack trace và tiến trình chết mã 139. Test đã gỡ hosted service thì bỏ qua.
if (app.Services.GetServices<IHostedService>().OfType<SchemaBootstrapService>().FirstOrDefault() is { } schema
    && !await DatabaseBootstrap.TryRunAsync(schema.StartAsync, connectionString, app.Logger))
{
    Environment.ExitCode = 1;
    return;
}

app.Run();

public partial class Program;
