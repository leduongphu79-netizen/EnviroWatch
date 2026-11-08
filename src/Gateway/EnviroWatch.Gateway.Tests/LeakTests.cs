using System.Net;
using System.Text;
using EnviroWatch.Gateway.Tests.Infrastructure;
using Microsoft.IdentityModel.Logging;

namespace EnviroWatch.Gateway.Tests;

/// <summary>
/// <c>UseSerilog</c> (Common) mặc định gán logger tĩnh <c>Log.Logger</c>: khi nhiều host test chạy SONG SONG, log của host này có thể chảy vào
/// sink của host khác (đã thấy thật). Production chỉ có một host mỗi tiến trình nên không bị. Test log chạy riêng, sau mọi test song song.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialCollection
{
    public const string Name = "serial-serilog";
}

/// <summary>
/// Log không chứa token, khóa, API key, mật khẩu, query string, cookie hay IP đầy đủ (design §6.4). Đi qua pipeline Serilog THẬT với mức lọc
/// THẬT của <c>appsettings.json</c>. Có ĐỐI CHỨNG: bật lại log của YARP ở mức Information thì chuỗi đánh dấu trong query PHẢI bị bắt — chứng
/// minh phép đếm hoạt động và chính cấu hình mức log là thứ đang bảo vệ.
/// </summary>
[Collection(SerialCollection.Name)]
public class LeakTests
{
    private const string QueryMarker = "QUERYLEAKMARKER7731";
    private const string PasswordMarker = "PasswordLeakMarker-5519-correct-horse";
    private const string CookieMarker = "COOKIELEAKMARKER4410";
    private const string ApiKeyMarker = "ewk_leakmarkerabc_LEAKSECRETLEAKSECRETLEAKSECRETLEAKSECRET123";
    private const string ClientIp = "198.51.100.77";

    private static async Task RunEveryFlow(GatewayFactory f)
    {
        var client = f.Client();
        var good = f.Token("admin");
        var expired = TokenForge.Sign(f.SigningKey, TokenForge.Claims(), TestData.Now.AddHours(-1));
        var forged = TokenForge.Sign(TestData.NewSigningKey(), TokenForge.Claims("admin"), TestData.Now);

        await client.Get("/api/identity/me", good, ClientIp);
        await client.Get("/api/identity/admin/users", expired, ClientIp);
        await client.Get("/api/identity/admin/users", forged, ClientIp);
        await client.Get("/api/environmental/map", TokenForge.Unsigned(TokenForge.Claims("admin")), ClientIp);
        await client.Get($"/api/environmental/regions/hanoi/history?metric={QueryMarker}&hours=24", good, ClientIp);
        await client.Get($"/nope?token={QueryMarker}", ip: ClientIp);

        var login = HttpExtensions.Request(HttpMethod.Post, "/api/identity/auth/login", ip: ClientIp);
        login.Content = new StringContent($$"""{"email":"a@test.invalid","password":"{{PasswordMarker}}"}""", Encoding.UTF8, "application/json");
        login.Headers.TryAddWithoutValidation("Cookie", "session=" + CookieMarker);
        await client.SendAsync(login);

        await client.Send(HttpMethod.Get, "/api/environmental/map", ip: ClientIp, apiKey: ApiKeyMarker);
        await client.Send(HttpMethod.Get, "/api/identity/me", good, ClientIp, ApiKeyMarker);
        await client.Send(HttpMethod.Get, "/api/identity/alert-rules", ip: ClientIp, apiKey: ApiKeyMarker);

        f.Stub.Respond = (_, _) => throw new HttpRequestException("Connection refused (identity-api:8080)");
        await client.Get("/api/identity/me", good, ClientIp);
        await client.Get($"/api/environmental/regions/hanoi/history?metric={QueryMarker}", good, ClientIp);
    }

    [Fact]
    public async Task Logs_contain_no_secrets_query_strings_cookies_or_full_client_ips()
    {
        var sink = new CapturingSink();
        using var f = new GatewayFactory(logs: sink);
        await RunEveryFlow(f);

        Assert.False(IdentityModelEventSource.ShowPII);
        Assert.NotEmpty(sink.Events);

        // Đối chứng dương: log truy cập CÓ ghi (route, danh tính, IP đã che) — nếu sink không nhận gì thì các phép đếm 0 bên dưới vô nghĩa.
        Assert.True(sink.Count("id-me") > 0);
        Assert.True(sink.Count("198.51.100.x") > 0);
        Assert.True(sink.Count("reason lifetime") > 0);
        Assert.True(sink.Count("reason bad-signature") > 0);

        Assert.Equal(0, sink.Count(f.SigningKey));
        Assert.Equal(0, sink.Count(QueryMarker));
        Assert.Equal(0, sink.Count(PasswordMarker));
        Assert.Equal(0, sink.Count(CookieMarker));
        Assert.Equal(0, sink.Count(ApiKeyMarker));
        Assert.Equal(0, sink.Count("LEAKSECRET"));
        Assert.Equal(0, sink.Count(ClientIp));
        Assert.Equal(0, sink.Count("eyJ"));          // phần đầu base64url của mọi JWT
        Assert.Equal(0, sink.Count("Bearer "));
    }

    /// <summary>Đối chứng: cùng luồng, chỉ bật lại log Information của YARP và Hosting → query string LỌT vào log (phép đếm bắt được).</summary>
    [Fact]
    public async Task Control_reenabling_library_info_logs_would_leak_the_query_string()
    {
        var sink = new CapturingSink();
        using var f = new GatewayFactory(new Dictionary<string, string?>
        {
            ["Serilog:MinimumLevel:Override:Yarp"] = "Information",
            ["Serilog:MinimumLevel:Override:Microsoft"] = "Information",
        }, sink);
        await RunEveryFlow(f);

        Assert.True(sink.Count(QueryMarker) > 0, "control failed: the capture did not see the query string even with library logs enabled");
    }

    /// <summary>Tầng 2: khóa nội bộ, API key, secret không bao giờ vào log; chỉ phần công khai ewk_&lt;keyId&gt; và trạng thái "configured".</summary>
    [Fact]
    public async Task Tier_2_logs_contain_neither_the_internal_key_nor_any_api_key_secret()
    {
        var sink = new CapturingSink();
        var identity = new IntrospectionStub();
        var internalKey = TestData.NewSigningKey();
        using var f = new GatewayFactory(new Dictionary<string, string?> { ["Gateway:Introspection:InternalKey"] = internalKey }, sink, introspection: identity);
        var good = identity.Activate();
        var unknown = IntrospectionStub.NewKey();
        var client = f.Client();
        await client.Send(HttpMethod.Get, "/api/environmental/map", ip: ClientIp, apiKey: good);
        await client.Send(HttpMethod.Get, "/api/environmental/map", ip: ClientIp, apiKey: unknown);
        await client.Send(HttpMethod.Get, "/api/environmental/map", ip: ClientIp, apiKey: ApiKeyMarker);
        identity.Mode = IntrospectionStub.Failure.Throw;
        await client.Send(HttpMethod.Get, "/api/environmental/map", ip: ClientIp, apiKey: IntrospectionStub.NewKey());

        Assert.True(sink.Count("apikey:ewk_" + IntrospectionStub.KeyIdOf(good)) > 0);
        Assert.True(sink.Count("internal key configured") > 0);
        Assert.True(sink.Count("fail closed") > 0);
        Assert.Equal(0, sink.Count(internalKey));
        Assert.Equal(0, sink.Count(good[17..]));
        Assert.Equal(0, sink.Count(unknown[17..]));
        Assert.Equal(0, sink.Count("LEAKSECRET"));
        Assert.Equal(0, sink.Count("identity-api:8080"));
    }

    [Fact]
    public async Task Upstream_failure_is_logged_for_operators_but_not_returned()
    {
        var sink = new CapturingSink();
        using var f = new GatewayFactory(logs: sink);
        f.Stub.Respond = (_, _) => throw new HttpRequestException("Connection refused (identity-api:8080)");
        var response = await f.Client().Get("/api/identity/alert-rules");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.True(sink.Count("reason upstream:Request") > 0);
    }
}
