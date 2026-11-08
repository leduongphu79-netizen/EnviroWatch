using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog.Core;
using Yarp.ReverseProxy.Forwarder;

namespace EnviroWatch.Gateway.Tests.Infrastructure;

/// <summary>
/// Host thật của Program.cs (cùng thứ tự middleware, JWT, policy, rate limit, CORS, route YARP của <c>appsettings.json</c> thật) ở môi trường
/// <c>Production</c>, nhưng: khóa ký ngẫu nhiên qua cấu hình, đích giả (<see cref="StubDestination"/>), đồng hồ điều khiển, hạn mức rất cao trừ
/// khi ca test đặt lại (để các ca không chặn nhau), IP client đặt bằng header test <c>X-Test-Remote-Ip</c> (TestServer không có IP).
/// </summary>
public sealed class GatewayFactory : WebApplicationFactory<Program>
{
    public const string RemoteIpHeader = "X-Test-Remote-Ip";
    public const string DefaultRemoteIp = "203.0.113.10";

    private readonly Dictionary<string, string?> _settings;
    private readonly CapturingSink? _logs;

    public GatewayFactory(IDictionary<string, string?>? settings = null, CapturingSink? logs = null, ManualTimeProvider? time = null, int keyBytes = 48, IntrospectionStub? introspection = null)
    {
        Time = time ?? new ManualTimeProvider(TestData.Now);
        SigningKey = TestData.NewSigningKey(keyBytes);
        _logs = logs;
        Introspection = introspection;
        _settings = new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = SigningKey,
            ["Gateway:Cors:AllowedOrigins:0"] = TestData.DevOrigin,
            ["Gateway:RateLimiting:Flood"] = "1000000",
            ["Gateway:RateLimiting:OverflowPermitLimit"] = "1000000",
            ["Gateway:RateLimiting:Introspect"] = "100000",
            ["Gateway:RateLimiting:AuthStrict"] = "100000",
            ["Gateway:RateLimiting:AuthToken"] = "100000",
            ["Gateway:RateLimiting:DataAnonymous"] = "100000",
            ["Gateway:RateLimiting:DataUser"] = "100000",
            ["Gateway:RateLimiting:DataDeveloper"] = "100000",
            ["Gateway:RateLimiting:Account"] = "100000",
        };

        // Giá trị null = BỎ khóa mặc định của factory (ví dụ không có origin CORS nào, như Production).
        foreach (var (k, v) in settings ?? new Dictionary<string, string?>())
        {
            if (v is null)
            {
                _settings.Remove(k);
            }
            else
            {
                _settings[k] = v;
            }
        }
    }

    public StubDestination Stub { get; } = new();

    /// <summary>Identity giả cho introspect (Tầng 2). <c>null</c> = không thay HttpClient (Tầng 2 tắt nếu không đặt khóa nội bộ).</summary>
    public IntrospectionStub? Introspection { get; }

    public ManualTimeProvider Time { get; }

    public string SigningKey { get; }

    public string Token(string role = "user", Guid? sub = null, TimeSpan? lifetime = null) =>
        TokenForge.Sign(SigningKey, TokenForge.Claims(role, sub), Time.GetUtcNow(), lifetime);

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IForwarderHttpClientFactory>();
            services.AddSingleton<IForwarderHttpClientFactory>(new StubDestination.Factory(Stub));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter());
            if (Introspection is not null)
            {
                services.AddHttpClient(EnviroWatch.Gateway.ApiKeys.IntrospectionClient.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => Introspection);
            }
            if (_logs is not null)
            {
                services.AddSingleton<ILogEventSink>(_logs);
            }
        });
    }

    /// <summary>CHỈ trong test: đặt <c>Connection.RemoteIpAddress</c> trước MỌI middleware của Gateway, rồi xóa header test.</summary>
    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, nextMiddleware) =>
            {
                var header = ctx.Request.Headers[RemoteIpHeader];
                ctx.Connection.RemoteIpAddress = IPAddress.Parse(header.Count > 0 ? header[0]! : DefaultRemoteIp);
                ctx.Request.Headers.Remove(RemoteIpHeader);
                return nextMiddleware(ctx);
            });
            next(app);
        };
    }
}

public static class HttpExtensions
{
    public static HttpRequestMessage Request(HttpMethod method, string path, string? token = null, string? ip = null, string? apiKey = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        }

        if (ip is not null)
        {
            request.Headers.TryAddWithoutValidation(GatewayFactory.RemoteIpHeader, ip);
        }

        if (apiKey is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
        }

        if (method == HttpMethod.Post || method == HttpMethod.Put || method == HttpMethod.Patch)
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        return request;
    }

    public static Task<HttpResponseMessage> Send(this HttpClient client, HttpMethod method, string path, string? token = null, string? ip = null, string? apiKey = null) =>
        client.SendAsync(Request(method, path, token, ip, apiKey));

    public static Task<HttpResponseMessage> Get(this HttpClient client, string path, string? token = null, string? ip = null) =>
        client.Send(HttpMethod.Get, path, token, ip);

    /// <summary>Thân ProblemDetails bỏ <c>traceId</c> (khác nhau mỗi request) để so "giống hệt từng byte".</summary>
    public static async Task<string> BodyWithoutTraceId(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return Regex.Replace(body, "\"traceId\":\"[^\"]*\"", "\"traceId\":\"-\"");
    }

    public static async Task<string> ProblemCode(this HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("type").GetString()!.Replace("https://envirowatch.local/problems/", string.Empty, StringComparison.Ordinal);
    }
}
