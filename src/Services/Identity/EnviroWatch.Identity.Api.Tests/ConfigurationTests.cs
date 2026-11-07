using System.Text.Json;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Khóa ký JWT kiểm lúc khởi động; file cấu hình THẬT trong repo không chứa bí mật (design §6.5).</summary>
public class ConfigurationTests
{
    public static TheoryData<string> BadKeys => new()
    {
        "",
        "   ",
        "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES",
        "change-me-please-use-a-32-plus-char-key",
        "my-placeholder-key-that-is-definitely-long-enough",
        "ReplaceMeWithARealKeyReplaceMeWithARealKeyReplaceMeWithA", // base64 hợp lệ: chỉ quy tắc từ khóa chặn
        "@@@@ not base64 at all @@@@ not base64 at all @@@@",
        Convert.ToBase64String(Enumerable.Range(1, 31).Select(i => (byte)i).ToArray()),
        Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()),
    };

    [Theory]
    [MemberData(nameof(BadKeys))]
    public void Service_refuses_to_start_with_a_bad_signing_key_and_does_not_print_it(string key)
    {
        using var factory = new IdentityApiFactory(settings: new Dictionary<string, string?> { ["Jwt:SigningKey"] = key });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var validation = Unwrap(error);
        var message = string.Join(" | ", validation.Failures);
        Assert.Contains("Jwt:SigningKey", message);
        Assert.Contains("JWT_SIGNING_KEY", message);
        if (!string.IsNullOrWhiteSpace(key))
        {
            Assert.DoesNotContain(key.Trim(), error.ToString());
        }
    }

    [Fact]
    public void Service_starts_with_a_random_48_byte_key()
    {
        using var factory = new IdentityApiFactory();
        using var client = factory.CreateClient();
        Assert.NotNull(client);
    }

    [Fact]
    public void Appsettings_contain_no_signing_key_and_the_production_work_factor_is_12()
    {
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            var text = File.ReadAllText(Path.Combine(RepoPaths.IdentityApi, file));
            Assert.DoesNotContain("SigningKey", text, StringComparison.OrdinalIgnoreCase);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoPaths.IdentityApi, "appsettings.json")));
        var identity = doc.RootElement.GetProperty("Identity");
        Assert.Equal(12, identity.GetProperty("Password").GetProperty("WorkFactor").GetInt32());
        Assert.Equal("00:15:00", doc.RootElement.GetProperty("Jwt").GetProperty("AccessTokenLifetime").GetString());
    }

    [Fact]
    public void Env_example_placeholder_is_rejected_by_the_key_rules()
    {
        // .env.example KHÔNG phải bí mật (được phép đọc). .env thật không bao giờ được đọc.
        var line = File.ReadAllLines(Path.Combine(RepoPaths.Root, ".env.example")).Single(l => l.StartsWith("JWT_SIGNING_KEY=", StringComparison.Ordinal));
        Assert.NotNull(JwtSigningKeyRules.Check(line["JWT_SIGNING_KEY=".Length..]));
    }

    [Fact]
    public void Options_validator_rejects_out_of_range_work_factor_and_lifetimes()
    {
        var validator = new IdentityServiceOptionsValidator();
        Assert.True(validator.Validate(null, new IdentityServiceOptions()).Succeeded);
        Assert.False(validator.Validate(null, new IdentityServiceOptions { Password = new PasswordOptions { WorkFactor = 4 } }).Succeeded);
        Assert.False(validator.Validate(null, new IdentityServiceOptions { Password = new PasswordOptions { WorkFactor = 15 } }).Succeeded);
        Assert.False(validator.Validate(null, new IdentityServiceOptions
        {
            RefreshToken = new RefreshTokenOptions { SlidingLifetime = TimeSpan.FromDays(40), AbsoluteLifetime = TimeSpan.FromDays(30) },
        }).Succeeded);

        var jwt = new JwtOptionsValidator();
        var ok = new JwtOptions { Issuer = "i", Audience = "a", SigningKey = TestData.NewSigningKey() };
        Assert.True(jwt.Validate(null, ok).Succeeded);
        Assert.False(jwt.Validate(null, new JwtOptions { Issuer = "i", Audience = "a", SigningKey = ok.SigningKey, AccessTokenLifetime = TimeSpan.FromHours(2) }).Succeeded);
        Assert.False(jwt.Validate(null, new JwtOptions { Issuer = "", Audience = "a", SigningKey = ok.SigningKey }).Succeeded);
    }

    private static OptionsValidationException Unwrap(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            if (e is OptionsValidationException ove)
            {
                return ove;
            }

            if (e is AggregateException agg && agg.InnerExceptions.OfType<OptionsValidationException>().FirstOrDefault() is { } inner)
            {
                return inner;
            }
        }

        throw new Xunit.Sdk.XunitException($"Không có OptionsValidationException: {error.GetType().Name}");
    }
}

public static class RepoPaths
{
    public static string Root { get; } = FindRoot();

    public static string IdentityApi => Path.Combine(Root, "src", "Services", "Identity", "EnviroWatch.Identity.Api");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EnviroWatch.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy EnviroWatch.sln");
    }
}
