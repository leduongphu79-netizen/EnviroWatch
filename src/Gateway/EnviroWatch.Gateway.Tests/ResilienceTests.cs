using System.Net;
using System.Text;
using EnviroWatch.Gateway.Tests.Infrastructure;

namespace EnviroWatch.Gateway.Tests;

/// <summary>Độ bền (design §7, câu 13) và health (§10, câu 16).</summary>
public class ResilienceTests
{
    private static readonly string[] InternalDetails = ["identity-api", "environmental-api", "8080", "10.9.8.7", "HttpRequestException", "SocketException", "   at ", "Yarp"];

    private static async Task AssertCleanProblem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, await response.ProblemCode());
        var body = await response.Content.ReadAsStringAsync();
        foreach (var leak in InternalDetails)
        {
            Assert.DoesNotContain(leak, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Unreachable_service_is_502_problem_without_internal_details()
    {
        using var f = new GatewayFactory();
        f.Stub.Respond = (_, _) => throw new HttpRequestException("Connection refused (identity-api:8080) 10.9.8.7",
            new System.Net.Sockets.SocketException(10061));
        await AssertCleanProblem(await f.Client().Get("/api/identity/alert-rules"), HttpStatusCode.BadGateway, "upstream-unavailable");
    }

    [Fact]
    public async Task Slow_service_is_504_after_the_cluster_activity_timeout()
    {
        using var f = new GatewayFactory(new Dictionary<string, string?>
        {
            ["ReverseProxy:Clusters:environmental-cluster:HttpRequest:ActivityTimeout"] = "00:00:01",
        });
        f.Stub.Respond = async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return StubDestination.DefaultResponse();
        };

        var started = DateTime.UtcNow;
        await AssertCleanProblem(await f.Client().Get("/api/environmental/map"), HttpStatusCode.GatewayTimeout, "upstream-timeout");
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.Zero, TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task Body_larger_than_the_limit_is_413_and_not_forwarded_while_the_limit_itself_passes()
    {
        using var f = new GatewayFactory();
        var client = f.Client();

        var atLimit = HttpExtensions.Request(HttpMethod.Post, "/api/identity/auth/login");
        atLimit.Content = new StringContent(new string('a', 32 * 1024), Encoding.ASCII, "application/json");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(atLimit)).StatusCode);

        var tooLarge = HttpExtensions.Request(HttpMethod.Post, "/api/identity/auth/login");
        tooLarge.Content = new StringContent(new string('a', 32 * 1024 + 1), Encoding.ASCII, "application/json");
        var before = f.Stub.Requests.Count;
        await AssertCleanProblem(await client.SendAsync(tooLarge), HttpStatusCode.RequestEntityTooLarge, "payload-too-large");
        Assert.Equal(before, f.Stub.Requests.Count);
    }

    /// <summary>Lỗi do SERVICE trả về được chuyển nguyên (service đã viết ProblemDetails sạch).</summary>
    [Fact]
    public async Task Service_error_responses_pass_through_unchanged()
    {
        using var f = new GatewayFactory();
        const string body = """{"type":"https://envirowatch.local/problems/region-not-found","title":"Region not found","status":404}""";
        f.Stub.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/problem+json"),
        });

        var response = await f.Client().Get("/api/environmental/regions/atlantis/current");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Gateway_health_is_liveness_only_and_stays_up_when_services_are_down()
    {
        using var f = new GatewayFactory();
        f.Stub.Respond = (_, _) => throw new HttpRequestException("down");
        Assert.Equal(HttpStatusCode.OK, (await f.Client().Get("/health")).StatusCode);
        Assert.Empty(f.Stub.Requests);
    }
}
