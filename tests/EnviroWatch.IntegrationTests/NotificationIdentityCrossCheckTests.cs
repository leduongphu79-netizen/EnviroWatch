using System.Security.Cryptography;
using System.Text.Json;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Hosting.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using IdentityJwtOptions = EnviroWatch.Identity.Api.JwtOptions;
using IdentityKeyRules = EnviroWatch.Identity.Api.JwtSigningKeyRules;
using NotificationClaims = EnviroWatch.Notification.Worker.Hosting.Security.JwtClaims;
using NotificationJwt = EnviroWatch.Notification.Worker.Hosting.Security.JwtSetup;
using NotificationJwtOptions = EnviroWatch.Notification.Worker.JwtOptions;
using NotificationKeyRules = EnviroWatch.Notification.Worker.JwtSigningKeyRules;
using NotificationRoles = EnviroWatch.Notification.Worker.Hosting.Security.JwtRoles;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Notification giữ BẢN SAO thứ ba của quy tắc khóa ký và tham số kiểm JWT (docs/notification-api-design.md §4.3). Test này ĐỎ khi một bên đổi mà bên kia không. Gateway ≡ Notification suy ra qua Identity
/// (Gateway có <c>GatewayIdentityCrossCheckTests</c>).
/// </summary>
public class NotificationIdentityCrossCheckTests
{
    private const string Issuer = "envirowatch";
    private const string Audience = "envirowatch-clients";

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    private static NotificationJwtOptions NotificationOptions(string key) => new() { Issuer = Issuer, Audience = Audience, SigningKey = key };

    private static IdentityJwtOptions IdentityOptions(string key) => new() { Issuer = Issuer, Audience = Audience, SigningKey = key };

    private static TokenValidationParameters NotificationParameters(string key, TimeProvider? time = null) =>
        NotificationJwt.CreateValidationParameters(NotificationOptions(key), NotificationKeyRules.ToSecurityKey(key), time ?? TimeProvider.System);

    private static TokenValidationParameters IdentityParameters(string key, TimeProvider? time = null)
    {
        var options = IdentityOptions(key);
        return JwtSetup.CreateValidationParameters(options, JwtSigningKey.From(Options.Create(options)), time ?? TimeProvider.System);
    }

    [Theory]
    [MemberData(nameof(JwtKeyCorpus.All), MemberType = typeof(JwtKeyCorpus))]
    public void Key_rules_give_the_same_verdict_and_reason(string key)
    {
        Assert.Equal(IdentityKeyRules.Check(key), NotificationKeyRules.Check(key));
        Assert.Equal(IdentityKeyRules.MinBytes, NotificationKeyRules.MinBytes);
    }

    [Fact]
    public void Validation_parameters_are_the_same_except_the_database_step()
    {
        var key = NewKey();
        var i = IdentityParameters(key);
        var n = NotificationParameters(key);

        Assert.Equal(i.ValidAlgorithms, n.ValidAlgorithms);
        Assert.Equal(i.ValidTypes, n.ValidTypes);
        Assert.Equal(i.ValidIssuer, n.ValidIssuer);
        Assert.Equal(i.ValidAudience, n.ValidAudience);
        Assert.Equal(i.ClockSkew, n.ClockSkew);
        Assert.Equal(i.NameClaimType, n.NameClaimType);
        Assert.Equal(i.RoleClaimType, n.RoleClaimType);
        Assert.Equal(
            (i.RequireSignedTokens, i.RequireExpirationTime, i.ValidateIssuer, i.ValidateAudience, i.ValidateLifetime, i.ValidateIssuerSigningKey),
            (n.RequireSignedTokens, n.RequireExpirationTime, n.ValidateIssuer, n.ValidateAudience, n.ValidateLifetime, n.ValidateIssuerSigningKey));
        Assert.NotNull(n.LifetimeValidator);

        var identityKey = (SymmetricSecurityKey)i.IssuerSigningKey;
        var notificationKey = (SymmetricSecurityKey)n.IssuerSigningKey;
        Assert.Equal(identityKey.KeyId, notificationKey.KeyId);
        Assert.Equal(identityKey.Key, notificationKey.Key);
        Assert.Equal(new IdentityJwtOptions().ClockSkew, new NotificationJwtOptions().ClockSkew);
    }

    [Fact]
    public void Claim_names_and_roles_are_the_same()
    {
        Assert.Equal(JwtClaims.Subject, NotificationClaims.Subject);
        Assert.Equal(JwtClaims.Role, NotificationClaims.Role);
        Assert.Equal(Roles.All, NotificationRoles.All);
    }

    [Fact]
    public void Configuration_section_and_key_names_are_the_same()
    {
        Assert.Equal(IdentityJwtOptions.SectionName, NotificationJwtOptions.SectionName);
        foreach (var name in new[] { nameof(IdentityJwtOptions.Issuer), nameof(IdentityJwtOptions.Audience), nameof(IdentityJwtOptions.SigningKey), nameof(IdentityJwtOptions.ClockSkew) })
        {
            Assert.NotNull(typeof(NotificationJwtOptions).GetProperty(name));
        }
    }

    /// <summary>Cấu hình không bí mật của ba service phải khớp: một token Identity phát phải qua được cả hai nơi kiểm.</summary>
    [Fact]
    public void Issuer_audience_and_skew_in_all_three_appsettings_files_match()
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
        var notification = Jwt("src/Services/Notification/EnviroWatch.Notification.Worker/appsettings.json");
        foreach (var name in new[] { "Issuer", "Audience", "ClockSkew" })
        {
            Assert.Equal(identity.GetProperty(name).GetString(), notification.GetProperty(name).GetString());
            Assert.Equal(gateway.GetProperty(name).GetString(), notification.GetProperty(name).GetString());
        }
    }

    /// <summary>Token do JwtTokenIssuer THẬT của Identity phát hành được Notification chấp nhận, và claim đọc ra đúng người (token sai khóa thì không).</summary>
    [Fact]
    public async Task Token_issued_by_identity_is_accepted_by_notification()
    {
        var key = NewKey();
        var options = Options.Create(IdentityOptions(key));
        var issuer = new JwtTokenIssuer(JwtSigningKey.From(options), options);
        var now = DateTimeOffset.UtcNow;
        var user = new UserAccount(Guid.NewGuid(), "a@test.invalid", "A", "hash", Roles.Developer, AccountStatus.Active, 3, 1, now, now, null, null, null);
        var token = issuer.Issue(user, now).Token;

        var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(token, NotificationParameters(key));

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(user.Id.ToString(), result.ClaimsIdentity.FindFirst(NotificationClaims.Subject)?.Value);
        Assert.Equal(Roles.Developer, result.ClaimsIdentity.FindFirst(NotificationClaims.Role)?.Value);
        Assert.True(NotificationJwt.HasRequiredClaims(new System.Security.Claims.ClaimsPrincipal(result.ClaimsIdentity)));

        Assert.False((await new JsonWebTokenHandler().ValidateTokenAsync(token, NotificationParameters(NewKey()))).IsValid);
    }

    public static TheoryData<string> AttackTokens => new() { "alg-none", "hs512", "expired", "wrong-issuer", "wrong-audience", "wrong-key" };

    /// <summary>Token tấn công bị CẢ HAI bộ tham số loại; một bên nới lỏng thì ca này đỏ.</summary>
    [Theory]
    [MemberData(nameof(AttackTokens))]
    public async Task Attack_tokens_are_rejected_by_both_sides(string kind)
    {
        var key = NewKey();
        var token = Forge(kind, key);

        Assert.False((await new JsonWebTokenHandler().ValidateTokenAsync(token, IdentityParameters(key))).IsValid);
        Assert.False((await new JsonWebTokenHandler().ValidateTokenAsync(token, NotificationParameters(key))).IsValid);
    }

    private static string Forge(string kind, string key)
    {
        if (kind == "alg-none")
        {
            var header = Convert.ToBase64String("""{"alg":"none","typ":"JWT"}"""u8.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var body = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
            {
                ["sub"] = Guid.NewGuid().ToString(), ["role"] = "admin", ["iss"] = Issuer, ["aud"] = Audience, ["exp"] = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds(),
            })).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return $"{header}.{body}.";
        }

        var now = DateTimeOffset.UtcNow;
        var signingKey = kind == "wrong-key" ? NewKey() : key;
        var bytes = Convert.FromBase64String(signingKey);
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = kind == "wrong-issuer" ? "someone-else" : Issuer,
            Audience = kind == "wrong-audience" ? "someone-else" : Audience,
            IssuedAt = kind == "expired" ? now.AddHours(-2).UtcDateTime : now.UtcDateTime,
            NotBefore = kind == "expired" ? now.AddHours(-2).UtcDateTime : now.UtcDateTime,
            Expires = kind == "expired" ? now.AddHours(-1).UtcDateTime : now.AddMinutes(5).UtcDateTime,
            Claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["role"] = "admin", ["tv"] = 1 },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(bytes), kind == "hs512" ? SecurityAlgorithms.HmacSha512 : SecurityAlgorithms.HmacSha256),
        });
    }
}
