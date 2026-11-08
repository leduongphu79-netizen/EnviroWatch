using System.Net;
using System.Text.Json;
using EnviroWatch.Gateway.Tests.Infrastructure;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Gateway.Tests;

/// <summary>JWT ở Gateway (design §2.1): HS256 cố định, iss/aud, hạn theo TimeProvider + skew 30 s, hình dạng claim.</summary>
public class JwtValidationTests : IClassFixture<JwtValidationTests.Fixture>
{
    private const string Protected = "/api/identity/me";

    private readonly Fixture _f;

    public JwtValidationTests(Fixture f)
    {
        _f = f;
    }

    public sealed class Fixture : IDisposable
    {
        public GatewayFactory Factory { get; } = new();

        public void Dispose() => Factory.Dispose();
    }

    private DateTimeOffset Now => _f.Factory.Time.GetUtcNow();

    private async Task AssertRejected(string token, string path = Protected)
    {
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().Get(path, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", await response.ProblemCode());
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().ToString());
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Fact]
    public async Task Valid_token_passes_and_the_bearer_is_forwarded_to_identity()
    {
        var token = _f.Factory.Token();
        var response = await _f.Factory.Client().Get(Protected, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Bearer " + token, _f.Factory.Stub.Last.Header("Authorization"));
    }

    [Fact]
    public async Task Missing_token_on_a_protected_route_is_401_problem()
    {
        var response = await _f.Factory.Client().Get(Protected);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", await response.ProblemCode());
    }

    /// <summary>Đồng hồ điều khiển: exp + 29 s vẫn qua, exp + 30 s (đúng skew) bị từ chối.</summary>
    [Fact]
    public async Task Expiry_is_enforced_with_a_30_second_skew_using_the_host_clock()
    {
        var time = new ManualTimeProvider(TestData.Now);
        using var factory = new GatewayFactory(time: time);
        var token = TokenForge.Sign(factory.SigningKey, TokenForge.Claims(), TestData.Now, TimeSpan.FromMinutes(15));
        var client = factory.Client();

        time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(29));
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Protected, token)).StatusCode);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Get(Protected, token)).StatusCode);
    }

    [Fact]
    public async Task Not_yet_valid_token_is_rejected_beyond_the_skew()
    {
        await AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, notBefore: Now.AddSeconds(31)));
        var withinSkew = TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, notBefore: Now.AddSeconds(29));
        Assert.Equal(HttpStatusCode.OK, (await _f.Factory.Client().Get(Protected, withinSkew)).StatusCode);
    }

    [Fact]
    public Task Token_without_exp_is_rejected() =>
        AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, includeExpiry: false));

    [Theory]
    [InlineData(48)]
    [InlineData(32)]
    [InlineData(64)]
    public Task Token_signed_with_another_key_is_rejected(int keyBytes) =>
        AssertRejected(TokenForge.Sign(TestData.NewSigningKey(keyBytes), TokenForge.Claims(), Now));

    [Fact]
    public Task Wrong_issuer_is_rejected() =>
        AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, issuer: "someone-else"));

    [Fact]
    public Task Wrong_audience_is_rejected() =>
        AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, audience: "other-clients"));

    [Fact]
    public Task Alg_none_is_rejected() => AssertRejected(TokenForge.Unsigned(TokenForge.Claims("admin")));

    [Fact]
    public Task Hs384_with_the_same_key_is_rejected() =>
        AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, algorithm: SecurityAlgorithms.HmacSha384));

    /// <summary>HS512 cần khóa ≥ 64 byte: Gateway riêng có khóa 64 byte để ký được bằng ĐÚNG khóa của nó.</summary>
    [Fact]
    public async Task Hs512_with_the_same_key_is_rejected()
    {
        using var factory = new GatewayFactory(keyBytes: 64);
        var token = TokenForge.Sign(factory.SigningKey, TokenForge.Claims(), TestData.Now, algorithm: SecurityAlgorithms.HmacSha512);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Client().Get(Protected, token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.Client().Get(Protected, factory.Token())).StatusCode);
    }

    /// <summary>Header HS256 hợp lệ nhưng phần chữ ký bị cắt bỏ: chỉ RequireSignedTokens chặn được (ValidAlgorithms vẫn thấy "HS256").</summary>
    [Fact]
    public Task Token_with_its_signature_stripped_is_rejected()
    {
        var parts = _f.Factory.Token("admin").Split('.');
        return AssertRejected($"{parts[0]}.{parts[1]}.", "/api/identity/admin/users");
    }

    [Fact]
    public Task Header_claiming_rs256_over_an_hmac_signature_is_rejected() =>
        AssertRejected(TokenForge.WithHeader(_f.Factory.Token(), """{"alg":"RS256","typ":"JWT"}"""));

    [Fact]
    public Task Other_token_type_is_rejected() =>
        AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now, tokenType: "at+jwt"));

    [Theory]
    [InlineData("sub")]
    [InlineData("role")]
    public Task Token_missing_a_required_claim_is_rejected(string claim)
    {
        var claims = TokenForge.Claims();
        claims.Remove(claim);
        return AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, claims, Now));
    }

    [Theory]
    [InlineData("superuser")]
    [InlineData("Admin")]
    [InlineData("")]
    public Task Unknown_role_is_rejected(string role) =>
        AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(role), Now));

    [Fact]
    public Task Non_guid_subject_is_rejected()
    {
        var claims = TokenForge.Claims();
        claims["sub"] = "alice";
        return AssertRejected(TokenForge.Sign(_f.Factory.SigningKey, claims, Now));
    }

    [Fact]
    public Task Role_edited_to_admin_with_the_old_signature_is_rejected() =>
        AssertRejected(TokenForge.ReplacePayload(_f.Factory.Token("user"), p => p["role"] = JsonSerializer.SerializeToElement("admin")),
            "/api/identity/admin/users");

    [Theory]
    [InlineData("Basic YWxpY2U6c2VjcmV0")]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    [InlineData("")]
    [InlineData("Bearer not.a.jwt")]
    public async Task Malformed_authorization_header_is_401(string header)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Protected);
        request.Headers.TryAddWithoutValidation("Authorization", header);
        var response = await _f.Factory.Client().SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Two_authorization_headers_are_401_even_if_one_is_valid()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Protected);
        request.Headers.TryAddWithoutValidation("Authorization", ["Bearer " + _f.Factory.Token(), "Bearer " + _f.Factory.Token()]);
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Fact]
    public async Task Rejection_body_never_reveals_why_the_token_failed()
    {
        var expired = TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), Now.AddHours(-2));
        var badSignature = TokenForge.Sign(TestData.NewSigningKey(), TokenForge.Claims(), Now);
        var client = _f.Factory.Client();
        var a = await (await client.Get(Protected, expired)).BodyWithoutTraceId();
        var b = await (await client.Get(Protected, badSignature)).BodyWithoutTraceId();
        Assert.Equal(a, b);
        Assert.DoesNotContain("IDX", a, StringComparison.Ordinal);
        Assert.DoesNotContain("signature", a, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lifetime", a, StringComparison.OrdinalIgnoreCase);
    }
}
