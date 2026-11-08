using EnviroWatch.Common.Health;
using EnviroWatch.Common.Logging;
using EnviroWatch.Common.Middleware;
using EnviroWatch.Gateway;
using EnviroWatch.Gateway.ApiKeys;
using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.RateLimiting;
using EnviroWatch.Gateway.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

// Thiết kế: docs/gateway-design.md (quyết định §14). Thứ tự middleware bên dưới là MỘT PHẦN của thiết kế bảo mật (§4.1).

var builder = WebApplication.CreateBuilder(args);
builder.UseEnviroWatchSerilog();

builder.WebHost.ConfigureKestrel((ctx, kestrel) =>
{
    kestrel.AddServerHeader = false;
    // Cùng giá trị với BodySizeMiddleware: middleware chặn theo Content-Length, Kestrel chặn thân chunked khi đọc.
    kestrel.Limits.MaxRequestBodySize = ctx.Configuration.GetValue<long?>("Gateway:MaxRequestBodyBytes") ?? 32 * 1024;
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddGatewayOptions(builder.Configuration);

// ---- JWT (chỉ kiểm, không phát hành) ----
builder.Services.AddSingleton<SymmetricSecurityKey>(sp => JwtSigningKeyRules.ToSecurityKey(sp.GetRequiredService<IOptions<JwtOptions>>().Value.SigningKey));
// Scheme mặc định chọn theo header: có X-Api-Key → ApiKey (Tầng 2), ngược lại → Bearer. Hai loại cùng lúc đã bị CredentialGuard trả 400.
const string SelectorScheme = "gateway";
builder.Services.AddAuthentication(SelectorScheme)
    .AddPolicyScheme(SelectorScheme, SelectorScheme, o => o.ForwardDefaultSelector = ctx =>
        ctx.Request.Headers.ContainsKey(CredentialGuardMiddleware.ApiKeyHeader) ? ApiKeyAuthenticationHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer()
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { });

// ---- Tầng 2: introspect API key ở Identity (design §8–§9) ----
builder.Services.AddSingleton<IntrospectionCache>();
builder.Services.AddSingleton<IntrospectionClient>();
builder.Services.AddSingleton<ApiKeyAuthenticator>();
builder.Services.AddHttpClient(IntrospectionClient.HttpClientName, (sp, client) =>
{
    client.BaseAddress = new Uri(sp.GetRequiredService<IOptions<GatewayOptions>>().Value.Introspection.IdentityAddress);
    client.Timeout = Timeout.InfiniteTimeSpan; // timeout do IntrospectionClient đặt (Gateway:Introspection:Timeout)
}).RemoveAllLoggers();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>, SymmetricSecurityKey, TimeProvider>((o, jwt, key, time) => GatewayJwt.Configure(o, jwt.Value, key, time));

// Policy ghi rõ scheme Bearer: một danh tính khác (API key, Tầng 2) không bao giờ thỏa policy cần đăng nhập.
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(GatewayPolicies.User, p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser())
    .AddPolicy(GatewayPolicies.Developer, p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser()
        .RequireRole(GatewayRoles.Developer, GatewayRoles.Admin))
    .AddPolicy(GatewayPolicies.Admin, p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser()
        .RequireRole(GatewayRoles.Admin));

// ---- rate limit (L1 flood + L3 theo route) ----
builder.Services.AddGatewayRateLimiting();

// ---- CORS: origin từ cấu hình, KHÔNG credentials, KHÔNG X-Api-Key từ trình duyệt (quyết định câu 9) ----
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<IOptions<GatewayOptions>>((o, gateway) =>
{
    var cors = gateway.Value.Cors;
    o.AddDefaultPolicy(p => p
        .WithOrigins(cors.AllowedOrigins)
        .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
        .WithHeaders("Authorization", "Content-Type", RequestIdMiddleware.Header)
        .WithExposedHeaders("Retry-After", RequestIdMiddleware.Header)
        .SetPreflightMaxAge(cors.PreflightMaxAge));
});

// ---- IP sau proxy: CHỈ khi khai báo KnownProxies / KnownNetworks (design §4.3) ----
builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<GatewayOptions>>((o, gateway) =>
{
    var settings = gateway.Value.ForwardedHeaders;
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    o.ForwardLimit = 1;
    // Mặc định framework tin loopback: không xóa thì một tiến trình trên cùng máy giả được IP.
    o.KnownProxies.Clear();
    o.KnownIPNetworks.Clear();
    foreach (var proxy in settings.KnownProxies)
    {
        o.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
    }

    foreach (var network in settings.KnownNetworks)
    {
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddGatewayTransforms();

builder.Services.AddEnviroWatchHealthChecks();

var app = builder.Build();

// Kiểm cấu hình TRƯỚC khi host start (như Identity 6023a7e): lỗi thành đúng MỘT dòng log nêu tên khóa + lý do (không bao giờ giá trị), thoát
// mã 1. ValidateOnStart vẫn giữ cho WebApplicationFactory (nó dừng entry point ngay sau Build).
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

var gatewayOptions = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
if (!gatewayOptions.Introspection.Enabled)
{
    app.Logger.LogWarning("API key authentication is disabled (INTERNAL_API_KEY not set): requests with X-Api-Key receive 503");
}
else
{
    // Chỉ "configured" — không bao giờ giá trị hay độ dài (như token WAQI của Ingestion).
    app.Logger.LogInformation("API key authentication enabled: internal key configured, revocation delay up to {PositiveTtl}",
        gatewayOptions.Introspection.PositiveTtl);
}

app.UseEnviroWatchExceptionHandler();
app.UseMiddleware<RequestIdMiddleware>();
app.UseMiddleware<AccessLogMiddleware>();
if (gatewayOptions.ForwardedHeaders.Enabled)
{
    app.UseForwardedHeaders();
}

app.UseMiddleware<HeaderSanitizerMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<FloodGuardMiddleware>();       // L1: trước mọi việc tốn kém, kể cả preflight
app.UseMiddleware<BodySizeMiddleware>();
app.UseCors();
app.UseRouting();
app.UseMiddleware<CredentialGuardMiddleware>();  // hình dạng credential, KHÔNG gọi Identity
app.UseAuthentication();
app.UseMiddleware<AuthenticationResultGuardMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();                             // L3: sau xác thực (phân vùng theo danh tính đã kiểm)

app.MapEnviroWatchHealth();
app.MapGet("/", () => Results.Ok(new { service = "gateway", status = "alive" })).WithMetadata(new GatewayEndpointName("root"));
app.MapReverseProxy(proxy => proxy.Use(ProxyTransforms.WriteForwarderErrorAsync));

// Allowlist: mọi đường / method không khớp route nào → cùng một 404, không chuyển tiếp (quyết định câu 1).
app.MapFallback("{**path}", ctx => GatewayProblems.WriteAsync(ctx, GatewayProblem.NotFound)).WithMetadata(new GatewayEndpointName("not-found"));

app.Run();

public partial class Program;
