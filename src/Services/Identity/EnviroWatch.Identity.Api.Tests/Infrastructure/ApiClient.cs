using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>Gọi API bằng HTTP thật (qua TestServer) và đọc JSON thô — test kiểm đúng cái client nhận được.</summary>
public sealed class ApiClient
{
    private readonly HttpClient _http;

    public ApiClient(HttpClient http)
    {
        _http = http;
    }

    public HttpClient Http => _http;

    public Task<HttpResponseMessage> PostJsonAsync(string path, object body, string? token = null) =>
        SendAsync(HttpMethod.Post, path, JsonContent.Create(body), token);

    public Task<HttpResponseMessage> PostRawAsync(string path, string raw, string? token = null) =>
        SendAsync(HttpMethod.Post, path, new StringContent(raw, Encoding.UTF8, "application/json"), token);

    public Task<HttpResponseMessage> PutJsonAsync(string path, object body, string? token = null) =>
        SendAsync(HttpMethod.Put, path, JsonContent.Create(body), token);

    public Task<HttpResponseMessage> PatchJsonAsync(string path, object body, string? token = null) =>
        SendAsync(HttpMethod.Patch, path, JsonContent.Create(body), token);

    public Task<HttpResponseMessage> GetAsync(string path, string? token = null) => SendAsync(HttpMethod.Get, path, null, token);

    public Task<HttpResponseMessage> DeleteAsync(string path, string? token = null) => SendAsync(HttpMethod.Delete, path, null, token);

    public async Task<HttpResponseMessage> RegisterAsync(string email, string password = TestData.Password, string displayName = "Test User") =>
        await PostJsonAsync("/api/v1/auth/register", new { email, password, displayName });

    public async Task<JsonElement> RegisterOkAsync(string email, string password = TestData.Password, string displayName = "Test User")
    {
        var response = await RegisterAsync(email, password, displayName);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await JsonAsync(response);
    }

    public Task<HttpResponseMessage> LoginAsync(string email, string password = TestData.Password) =>
        PostJsonAsync("/api/v1/auth/login", new { email, password });

    /// <summary>Đăng ký + đăng nhập, trả JSON đăng nhập (accessToken, refreshToken, user).</summary>
    public async Task<JsonElement> SignUpAsync(string email, string password = TestData.Password)
    {
        await RegisterOkAsync(email, password);
        var login = await LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return await JsonAsync(login);
    }

    public async Task<string> AccessTokenAsync(string email, string password = TestData.Password) =>
        (await SignUpAsync(email, password)).GetProperty("accessToken").GetString()!;

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Mã lỗi = phần cuối của <c>type</c> trong ProblemDetails.</summary>
    public static async Task<string> ProblemCodeAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var type = (await JsonAsync(response)).GetProperty("type").GetString()!;
        return type[(type.LastIndexOf('/') + 1)..];
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, string? token)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return _http.SendAsync(request);
    }
}
