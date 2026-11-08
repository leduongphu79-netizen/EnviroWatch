using System.Security.Cryptography;
using System.Text.Json;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Hosting.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using GatewayClaims = EnviroWatch.Gateway.Security.GatewayClaims;
using GatewayJwt = EnviroWatch.Gateway.Security.GatewayJwt;
using GatewayJwtOptions = EnviroWatch.Gateway.Security.JwtOptions;
using GatewayKeyRules = EnviroWatch.Gateway.Security.JwtSigningKeyRules;
using GatewayRoles = EnviroWatch.Gateway.Security.GatewayRoles;
using IdentityJwtOptions = EnviroWatch.Identity.Api.JwtOptions;
using IdentityKeyRules = EnviroWatch.Identity.Api.JwtSigningKeyRules;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Gateway giữ BẢN SAO quy tắc khóa ký và tham số kiểm JWT của Identity (docs/gateway-design.md §2.3, quyết định câu 3). Test này ĐỎ khi một
/// bên đổi mà bên kia không.
/// </summary>
public class GatewayIdentityCrossCheckTests
{
    public static TheoryData<string> KeyCorpus()
    {
        var data = new TheoryData<string>
        {
            "",
            "   ",
            "\t",
            "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES",
            "replace_with_base64_of_48_random_bytes",
            "change-me-please-use-a-32-plus-char-key",
            "my-placeholder-key-that-is-definitely-long-enough",
            "ReplaceMeWithARealKeyReplaceMeWithARealKeyReplaceMeWithA",
            "ChangeMeChangeMeChangeMeChangeMeChangeMeChangeMe",
            "exampleexampleexampleexampleexampleexampleexample",
            "@@@@ not base64 at all @@@@ not base64 at all @@@@",
            "QUJD",
        };

        // 31 / 32 byte; 15 / 16 giá trị byte khác nhau; một giá trị lặp; khóa ngẫu nhiên các độ dài (sinh lúc chạy, không phải bí mật).
        data.Add(Convert.ToBase64String(Enumerable.Range(1, 31).Select(i => (byte)i).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i % 15)).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i % 16)).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()));
        foreach (var size in new[] { 16, 32, 48, 64 })
        {
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(size));
            data.Add(key);
            data.Add("  " + key + "  ");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(KeyCorpus))]
    public void Key_rules_give_the_same_verdict_and_reason(string key)
    {
        Assert.Equal(IdentityKeyRules.Check(key), GatewayKeyRules.Check(key));
        Assert.Equal(IdentityKeyRules.MinBytes, GatewayKeyRules.MinBytes);
    }

    public static TheoryData<string> ApiKeyCorpus()
    {
        var data = new TheoryData<string>
        {
            "", " ", "ewk_", "ewk_abcdefghijkl_" + new string('a', 43), "ewk_ABCDEFGHIJKL_" + new string('a', 43),
            "ewk_abcdefghijk1_" + new string('a', 43), "ewk_abcdefghijk8_" + new string('a', 43), "ewk_abcdefghijkl-" + new string('a', 43),
            "ewk_abcdefghijkl_" + new string('a', 42), "ewk_abcdefghijkl_" + new string('a', 44), "ewk_abcdefghijkl_" + new string('a', 42) + "=",
            "ewk_abcdefghijkl_" + new string('a', 42) + "+", "ewk_abcdefghijkl_" + new string('-', 43), "ewk_abcdefghijkl_" + new string('_', 43),
            "EWK_abcdefghijkl_" + new string('a', 43), "xewk_abcdefghijk_" + new string('a', 43), "ewk_abcdefghijkl_" + new string((char)0xE9, 43),
        };

        // Key do CHÍNH Identity sinh (ApiKeyFormat.Create) — định dạng thật.
        var secrets = new EnviroWatch.Identity.Api.Domain.Security.RandomSecretGenerator();
        for (var i = 0; i < 20; i++)
        {
            data.Add(EnviroWatch.Identity.Api.Domain.ApiKeys.ApiKeyFormat.Create(secrets).FullKey);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ApiKeyCorpus))]
    public void Api_key_format_check_gives_the_same_verdict_and_key_id(string key)
    {
        var identity = EnviroWatch.Identity.Api.Domain.ApiKeys.ApiKeyFormat.TryParse(key, out var identityKeyId, out _);
        var gateway = EnviroWatch.Gateway.ApiKeys.ApiKeyFormat.TryParse(key, out var gatewayKeyId);
        Assert.Equal(identity, gateway);
        Assert.Equal(identityKeyId, gatewayKeyId);
        Assert.Equal(EnviroWatch.Identity.Api.Domain.ApiKeys.ApiKeyFormat.Length, EnviroWatch.Gateway.ApiKeys.ApiKeyFormat.Length);
    }

    /// <summary>Đường gọi và tên header của endpoint introspect: Gateway gọi đúng chỗ Identity map, và chỗ đó nằm ngoài /api/v1.</summary>
    [Fact]
    public void Introspection_path_and_header_match_the_identity_endpoint()
    {
        Assert.Equal(EnviroWatch.Identity.Api.Hosting.InternalEndpoints.IntrospectPath, "/" + EnviroWatch.Gateway.ApiKeys.IntrospectionClient.Path);
        Assert.Equal(EnviroWatch.Identity.Api.Hosting.InternalEndpoints.KeyHeader, EnviroWatch.Gateway.ApiKeys.IntrospectionClient.KeyHeader);
        Assert.DoesNotContain("/api/v1", EnviroWatch.Identity.Api.Hosting.InternalEndpoints.IntrospectPath);
    }

    [Fact]
    public void Validation_parameters_are_the_same_except_the_database_step()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var identityOptions = new IdentityJwtOptions { Issuer = "envirowatch", Audience = "envirowatch-clients", SigningKey = key };
        var gatewayOptions = new GatewayJwtOptions { Issuer = "envirowatch", Audience = "envirowatch-clients", SigningKey = key };
        var identityKey = JwtSigningKey.From(Options.Create(identityOptions));

        var i = JwtSetup.CreateValidationParameters(identityOptions, identityKey, TimeProvider.System);
        var g = GatewayJwt.CreateValidationParameters(gatewayOptions, GatewayKeyRules.ToSecurityKey(key), TimeProvider.System);

        Assert.Equal(i.ValidAlgorithms, g.ValidAlgorithms);
        Assert.Equal(i.ValidTypes, g.ValidTypes);
        Assert.Equal(i.ValidIssuer, g.ValidIssuer);
        Assert.Equal(i.ValidAudience, g.ValidAudience);
        Assert.Equal(i.ClockSkew, g.ClockSkew);
        Assert.Equal(i.NameClaimType, g.NameClaimType);
        Assert.Equal(i.RoleClaimType, g.RoleClaimType);
        Assert.Equal(
            (i.RequireSignedTokens, i.RequireExpirationTime, i.ValidateIssuer, i.ValidateAudience, i.ValidateLifetime, i.ValidateIssuerSigningKey),
            (g.RequireSignedTokens, g.RequireExpirationTime, g.ValidateIssuer, g.ValidateAudience, g.ValidateLifetime, g.ValidateIssuerSigningKey));
        Assert.NotNull(g.LifetimeValidator);
        Assert.Equal(identityKey.SecurityKey.KeyId, ((Microsoft.IdentityModel.Tokens.SymmetricSecurityKey)g.IssuerSigningKey).KeyId);
        Assert.Equal(identityKey.SecurityKey.Key, ((Microsoft.IdentityModel.Tokens.SymmetricSecurityKey)g.IssuerSigningKey).Key);
        Assert.Equal(new IdentityJwtOptions().ClockSkew, new GatewayJwtOptions().ClockSkew);
    }

    [Fact]
    public void Claim_names_and_roles_are_the_same()
    {
        Assert.Equal(JwtClaims.Subject, GatewayClaims.Subject);
        Assert.Equal(JwtClaims.Role, GatewayClaims.Role);
        Assert.Equal(Roles.All, GatewayRoles.All);
    }

    /// <summary>Cấu hình không bí mật trong hai file appsettings.json (nguồn, không phải output: hai project cùng tên file) phải khớp.</summary>
    [Fact]
    public void Issuer_audience_and_skew_in_both_appsettings_files_match()
    {
        static JsonElement Jwt(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EnviroWatch.sln")))
            {
                dir = dir.Parent;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, relative)));
            return doc.RootElement.GetProperty("Jwt").Clone();
        }

        var identity = Jwt("src/Services/Identity/EnviroWatch.Identity.Api/appsettings.json");
        var gateway = Jwt("src/Gateway/EnviroWatch.Gateway/appsettings.json");
        foreach (var name in new[] { "Issuer", "Audience", "ClockSkew" })
        {
            Assert.Equal(identity.GetProperty(name).GetString(), gateway.GetProperty(name).GetString());
        }
    }

    /// <summary>Token do JwtTokenIssuer THẬT của Identity phát hành được tham số của Gateway chấp nhận (và token sai khóa thì không).</summary>
    [Fact]
    public async Task Token_issued_by_identity_is_accepted_by_the_gateway()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var identityOptions = Options.Create(new IdentityJwtOptions { Issuer = "envirowatch", Audience = "envirowatch-clients", SigningKey = key });
        var issuer = new JwtTokenIssuer(JwtSigningKey.From(identityOptions), identityOptions);
        var now = DateTimeOffset.UtcNow;
        var user = new UserAccount(Guid.NewGuid(), "a@test.invalid", "A", "hash", Roles.Developer, AccountStatus.Active, 3, 1, now, now, null, null, null);
        var token = issuer.Issue(user, now).Token;

        var gatewayOptions = new GatewayJwtOptions { Issuer = "envirowatch", Audience = "envirowatch-clients", SigningKey = key };
        var parameters = GatewayJwt.CreateValidationParameters(gatewayOptions, GatewayKeyRules.ToSecurityKey(key), TimeProvider.System);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);
        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(user.Id.ToString(), result.ClaimsIdentity.FindFirst(GatewayClaims.Subject)?.Value);
        Assert.Equal(Roles.Developer, result.ClaimsIdentity.FindFirst(GatewayClaims.Role)?.Value);

        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var wrong = GatewayJwt.CreateValidationParameters(gatewayOptions, GatewayKeyRules.ToSecurityKey(otherKey), TimeProvider.System);
        Assert.False((await new JsonWebTokenHandler().ValidateTokenAsync(token, wrong)).IsValid);
    }
}
