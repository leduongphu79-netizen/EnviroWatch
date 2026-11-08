using System.Security.Claims;
using EnviroWatch.Notification.Worker.Hosting.Security;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Logging;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Quy tắc khóa + tham số kiểm token (design §4.1, §4.2). Đường HTTP đầy đủ ở <c>InboxAuthenticationTests</c>.</summary>
public class JwtConfigurationTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    private static JwtOptions Options(string? key = null, string issuer = "envirowatch", string audience = "envirowatch-clients", TimeSpan? skew = null) => new()
    {
        Issuer = issuer,
        Audience = audience,
        SigningKey = key ?? TokenForge.NewSigningKey(),
        ClockSkew = skew ?? TimeSpan.FromSeconds(30),
    };

    private static async Task<TokenValidationResult> Validate(string token, JwtOptions options, TimeProvider? time = null)
    {
        var parameters = JwtSetup.CreateValidationParameters(options, JwtSigningKeyRules.ToSecurityKey(options.SigningKey), time ?? new ManualTimeProvider(Now));
        return await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(token, parameters);
    }

    private static readonly JwtOptionsValidator Validator = new();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_key_is_valid_and_turns_the_api_off(string key)
    {
        var options = Options(key, issuer: "", audience: "");
        Assert.True(Validator.Validate(null, options).Succeeded);
        Assert.False(options.IsApiEnabled);
    }

    [Fact]
    public void A_good_key_turns_the_api_on()
    {
        var options = Options();
        Assert.True(Validator.Validate(null, options).Succeeded);
        Assert.True(options.IsApiEnabled);
    }

    public static TheoryData<string> WeakKeys() => new()
    {
        "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES",
        "change-me-please-use-a-32-plus-char-key",
        "my-placeholder-key-that-is-definitely-long-enough",
        "exampleexampleexampleexampleexampleexampleexample",
        "ChangeMeChangeMeChangeMeChangeMeChangeMeChangeMe",
        "ReplaceMeWithARealKeyReplaceMeWithARealKeyReplaceMeWithA",
        "@@@@ not base64 at all @@@@ not base64 at all @@@@",
        "QUJD",
        Convert.ToBase64String(Enumerable.Range(1, 31).Select(i => (byte)i).ToArray()),
        Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()),
        Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i % 15)).ToArray()),
    };

    [Theory]
    [MemberData(nameof(WeakKeys))]
    public void A_weak_key_is_refused_and_the_message_never_contains_it(string key)
    {
        var result = Validator.Validate(null, Options(key));
        Assert.True(result.Failed);
        Assert.Contains("Jwt:SigningKey", result.FailureMessage);
        Assert.DoesNotContain(key, result.FailureMessage);
    }

    [Theory]
    [InlineData(32, true)]
    [InlineData(31, false)]
    public void Key_length_boundary(int bytes, bool accepted)
    {
        var key = Convert.ToBase64String(Enumerable.Range(1, bytes).Select(i => (byte)i).ToArray());
        Assert.Equal(accepted, Validator.Validate(null, Options(key)).Succeeded);
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(15, false)]
    public void Distinct_byte_boundary(int distinct, bool accepted)
    {
        var key = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i % distinct)).ToArray());
        Assert.Equal(accepted, Validator.Validate(null, Options(key)).Succeeded);
    }

    [Fact]
    public void Empty_issuer_or_audience_with_a_key_is_refused()
    {
        Assert.Contains("Jwt:Issuer", Validator.Validate(null, Options(issuer: " ")).FailureMessage);
        Assert.Contains("Jwt:Audience", Validator.Validate(null, Options(audience: "")).FailureMessage);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    public void Clock_skew_is_bounded(int seconds, bool accepted)
    {
        Assert.Equal(accepted, Validator.Validate(null, Options(skew: TimeSpan.FromSeconds(seconds))).Succeeded);
    }

    [Fact]
    public void Real_appsettings_has_issuer_and_audience_but_never_a_signing_key()
    {
        var config = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json").Build();
        Assert.Equal("envirowatch", config["Jwt:Issuer"]);
        Assert.Equal("envirowatch-clients", config["Jwt:Audience"]);
        Assert.Equal("00:00:30", config["Jwt:ClockSkew"]);
        Assert.Null(config["Jwt:SigningKey"]);
    }

    [Fact]
    public void Identity_model_pii_logging_stays_off() => Assert.False(IdentityModelEventSource.ShowPII);

    // ---------- tham số kiểm token ----------

    [Fact]
    public async Task A_correct_token_is_accepted_and_keeps_the_raw_claim_names()
    {
        var options = Options();
        var sub = Guid.NewGuid();
        var result = await Validate(TokenForge.Sign(options.SigningKey, TokenForge.Claims(sub, "developer"), Now), options);

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(sub.ToString(), result.ClaimsIdentity.FindFirst(JwtClaims.Subject)?.Value);
        Assert.Equal("developer", result.ClaimsIdentity.FindFirst(JwtClaims.Role)?.Value);
    }

    [Theory]
    [InlineData(SecurityAlgorithms.HmacSha384)]
    [InlineData(SecurityAlgorithms.HmacSha512)]
    public async Task Other_hmac_algorithms_with_the_same_key_are_refused(string algorithm)
    {
        var options = Options(TokenForge.NewSigningKey(64));
        Assert.False((await Validate(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, algorithm: algorithm), options)).IsValid);
    }

    [Fact]
    public async Task Unsigned_token_is_refused()
    {
        var options = Options();
        var claims = TokenForge.Claims();
        claims["iss"] = "envirowatch";
        claims["aud"] = "envirowatch-clients";
        claims["exp"] = Now.AddMinutes(15).ToUnixTimeSeconds();
        Assert.False((await Validate(TokenForge.Unsigned(claims), options)).IsValid);
    }

    [Fact]
    public async Task Header_claiming_rs256_over_an_hmac_signature_is_refused()
    {
        var options = Options();
        var token = TokenForge.WithHeader(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now), """{"alg":"RS256","typ":"JWT"}""");
        Assert.False((await Validate(token, options)).IsValid);
    }

    [Fact]
    public async Task Wrong_key_issuer_audience_type_are_refused()
    {
        var options = Options();
        Assert.False((await Validate(TokenForge.Sign(TokenForge.NewSigningKey(), TokenForge.Claims(), Now), options)).IsValid);
        Assert.False((await Validate(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, issuer: "someone-else"), options)).IsValid);
        Assert.False((await Validate(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, audience: "someone-else"), options)).IsValid);
        Assert.False((await Validate(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, tokenType: "at+jwt"), options)).IsValid);
    }

    [Fact]
    public async Task A_payload_edited_after_signing_is_refused()
    {
        var options = Options();
        var token = TokenForge.ReplacePayload(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now), p =>
            p["sub"] = System.Text.Json.JsonSerializer.SerializeToElement(Guid.NewGuid().ToString()));
        Assert.False((await Validate(token, options)).IsValid);
    }

    [Fact]
    public async Task Token_without_expiry_is_refused()
    {
        var options = Options();
        Assert.False((await Validate(TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, includeExpiry: false), options)).IsValid);
    }

    [Fact]
    public async Task Expiry_honours_the_host_clock_and_exactly_the_30_second_skew()
    {
        var options = Options();
        var token = TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, TimeSpan.FromMinutes(15));
        var expires = Now.AddMinutes(15);

        Assert.True((await Validate(token, options, new ManualTimeProvider(expires.AddSeconds(29)))).IsValid);
        Assert.False((await Validate(token, options, new ManualTimeProvider(expires.AddSeconds(30)))).IsValid);
    }

    [Fact]
    public async Task Not_before_honours_the_skew()
    {
        var options = Options();
        var token = TokenForge.Sign(options.SigningKey, TokenForge.Claims(), Now, notBefore: Now.AddMinutes(1));

        Assert.False((await Validate(token, options, new ManualTimeProvider(Now.AddSeconds(29)))).IsValid);
        Assert.True((await Validate(token, options, new ManualTimeProvider(Now.AddSeconds(30)))).IsValid);
    }

    // ---------- hình dạng claim sau khi chữ ký đúng ----------

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    [Theory]
    [InlineData("user")]
    [InlineData("developer")]
    [InlineData("admin")]
    public void Every_real_role_is_accepted(string role) =>
        Assert.True(JwtSetup.HasRequiredClaims(Principal(("sub", Guid.NewGuid().ToString()), ("role", role))));

    public static TheoryData<string?, string?> BadShapes => new()
    {
        { null, "user" },
        { "not-a-guid", "user" },
        { "00000000-0000-0000-0000-000000000000", "user" },
        { "0b1c2d3e-0000-4000-8000-000000000001", null },
        { "0b1c2d3e-0000-4000-8000-000000000001", "root" },
        { "0b1c2d3e-0000-4000-8000-000000000001", "USER" },
        { "0b1c2d3e-0000-4000-8000-000000000001", "" },
    };

    [Theory]
    [MemberData(nameof(BadShapes))]
    public void Missing_or_unknown_sub_and_role_are_refused(string? sub, string? role)
    {
        var claims = new List<(string, string)>();
        if (sub is not null)
        {
            claims.Add(("sub", sub));
        }

        if (role is not null)
        {
            claims.Add(("role", role));
        }

        Assert.False(JwtSetup.HasRequiredClaims(Principal(claims.ToArray())));
    }

    [Fact]
    public void No_principal_is_refused() => Assert.False(JwtSetup.HasRequiredClaims(null));
}
