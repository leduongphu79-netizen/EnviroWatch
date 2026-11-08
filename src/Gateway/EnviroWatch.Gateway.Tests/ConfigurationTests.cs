using System.Text.Json;
using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;

namespace EnviroWatch.Gateway.Tests;

/// <summary>
/// Kiểm cấu hình lúc khởi động (design §2.2, §4, §5). Dựng ĐÚNG đăng ký của Program.cs (<see cref="GatewaySetup.AddGatewayOptions"/>) bằng DI thuần
/// và gọi <c>IStartupValidator</c> — tất định; ca "tiến trình thật" chứng minh Program.cs thoát mã 1 với đúng một dòng lý do.
/// </summary>
public class ConfigurationTests
{
    /// <summary>Cùng bộ ca với ConfigurationTests của Identity (đối chiếu đầy đủ ở IntegrationTests).</summary>
    public static TheoryData<string> BadKeys => new()
    {
        "",
        "   ",
        "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES",
        "change-me-please-use-a-32-plus-char-key",
        "my-placeholder-key-that-is-definitely-long-enough",
        "ReplaceMeWithARealKeyReplaceMeWithARealKeyReplaceMeWithA",
        "@@@@ not base64 at all @@@@ not base64 at all @@@@",
        Convert.ToBase64String(Enumerable.Range(1, 31).Select(i => (byte)i).ToArray()),
        Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()),
    };

    private static Dictionary<string, string?> GoodSettings() => new()
    {
        ["Jwt:Issuer"] = "envirowatch",
        ["Jwt:Audience"] = "envirowatch-clients",
        ["Jwt:SigningKey"] = TestData.NewSigningKey(),
    };

    private static Exception? Validate(IDictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddInMemoryCollection(settings)
            .Build();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IProxyConfigProvider>(new ConfigProxyProvider(config));
        services.AddGatewayOptions(config);
        using var provider = services.BuildServiceProvider();
        try
        {
            provider.GetRequiredService<IStartupValidator>().Validate();
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    [Theory]
    [MemberData(nameof(BadKeys))]
    public void Bad_signing_key_refuses_startup_and_is_never_printed(string key)
    {
        var settings = GoodSettings();
        settings["Jwt:SigningKey"] = key;

        var message = Assert.IsAssignableFrom<OptionsValidationException>(Validate(settings)).ToString();

        Assert.Contains("Jwt:SigningKey", message);
        Assert.Contains("JWT_SIGNING_KEY", message);
        if (!string.IsNullOrWhiteSpace(key))
        {
            Assert.DoesNotContain(key.Trim(), message);
        }
    }

    [Fact]
    public void Good_configuration_with_the_real_appsettings_passes() => Assert.Null(Validate(GoodSettings()));

    [Theory]
    [InlineData("Jwt:Issuer", "")]
    [InlineData("Jwt:Audience", " ")]
    [InlineData("Jwt:ClockSkew", "00:05:00")]
    [InlineData("Gateway:Cors:AllowedOrigins:0", "*")]
    [InlineData("Gateway:Cors:AllowedOrigins:0", "http://localhost:5173/")]
    [InlineData("Gateway:Cors:AllowedOrigins:0", "http://localhost:5173/app")]
    [InlineData("Gateway:Cors:AllowedOrigins:0", "localhost:5173")]
    [InlineData("Gateway:Cors:AllowedOrigins:0", "ftp://localhost")]
    [InlineData("Gateway:Cors:AllowedOrigins:0", "http://*.example.org")]
    [InlineData("Gateway:RateLimiting:Flood", "1200")]
    [InlineData("Gateway:RateLimiting:DataDeveloper", "1500")]
    [InlineData("Gateway:RateLimiting:AuthStrict", "0")]
    [InlineData("Gateway:RateLimiting:Window", "00:00:00")]
    [InlineData("Gateway:RateLimiting:MaxPartitions", "0")]
    [InlineData("Gateway:ForwardedHeaders:KnownProxies:0", "not-an-ip")]
    [InlineData("Gateway:ForwardedHeaders:KnownNetworks:0", "10.0.0.0")]
    [InlineData("Gateway:MaxRequestBodyBytes", "100000000")]
    public void Invalid_setting_refuses_startup(string key, string value)
    {
        var settings = GoodSettings();
        settings[key] = value;
        var error = Assert.IsAssignableFrom<OptionsValidationException>(Validate(settings));
        Assert.Contains(key.Split(':')[0], error.Message);
    }

    [Fact]
    public void Real_appsettings_files_contain_no_signing_key_and_production_allows_no_origin()
    {
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));
            Assert.DoesNotContain("SigningKey", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("InternalKey", text, StringComparison.OrdinalIgnoreCase);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        Assert.Equal(0, doc.RootElement.GetProperty("Gateway").GetProperty("Cors").GetProperty("AllowedOrigins").GetArrayLength());
    }

    /// <summary>Con số mặc định theo quyết định câu 7.</summary>
    [Fact]
    public void Default_rate_limits_match_the_approved_numbers()
    {
        var r = new GatewayOptions().RateLimiting;
        Assert.Equal((1500, 20, 30, 240, 600, 1200, 120, 20), (r.Flood, r.AuthStrict, r.AuthToken, r.DataAnonymous, r.DataUser, r.DataDeveloper, r.Account, r.Introspect));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        var json = doc.RootElement.GetProperty("Gateway").GetProperty("RateLimiting");
        Assert.Equal(r.Flood, json.GetProperty("Flood").GetInt32());
        Assert.Equal(r.DataAnonymous, json.GetProperty("DataAnonymous").GetInt32());
        Assert.Equal(r.DataUser, json.GetProperty("DataUser").GetInt32());
        Assert.Equal(r.AuthStrict, json.GetProperty("AuthStrict").GetInt32());
    }

    /// <summary>Tiến trình THẬT: khóa xấu → mã 1 (không phải tín hiệu), đúng MỘT dòng nêu tên khóa, không stack trace, giá trị khóa 0 lần.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("change-me-please-use-a-32-plus-char-key")]
    [InlineData("AAECAwQFBgcICQoLDA0ODw==")] // base64 của byte 0..15 (16 byte), giá trị thử, không phải bí mật
    public async Task Real_process_exits_with_code_1_when_the_signing_key_is_bad(string key)
    {
        var (exitCode, output) = await GatewayProcess.RunAsync(new Dictionary<string, string?> { ["Jwt__SigningKey"] = key });

        Assert.Equal(1, exitCode);
        Assert.Single(output.Split('\n'), line => line.Contains("Jwt:SigningKey", StringComparison.Ordinal));
        Assert.DoesNotContain("Unhandled exception", output);
        Assert.DoesNotContain("   at ", output);
        if (!string.IsNullOrWhiteSpace(key))
        {
            Assert.DoesNotContain(key, output);
        }
    }

    [Fact]
    public async Task Real_process_refuses_a_wildcard_cors_origin()
    {
        var (exitCode, output) = await GatewayProcess.RunAsync(new Dictionary<string, string?>
        {
            ["Jwt__SigningKey"] = TestData.NewSigningKey(),
            ["Gateway__Cors__AllowedOrigins__0"] = "*",
        });
        Assert.Equal(1, exitCode);
        Assert.Contains("Gateway:Cors:AllowedOrigins:0", output);
    }

    /// <summary>IProxyConfigProvider đọc từ cấu hình, như YARP LoadFromConfig, để validator bảng route chạy trong DI thuần.</summary>
    private sealed class ConfigProxyProvider(IConfiguration config) : IProxyConfigProvider
    {
        public IProxyConfig GetConfig()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddReverseProxy().LoadFromConfig(config.GetSection("ReverseProxy"));
            using var provider = services.BuildServiceProvider();
            return provider.GetRequiredService<IProxyConfigProvider>().GetConfig();
        }
    }
}
