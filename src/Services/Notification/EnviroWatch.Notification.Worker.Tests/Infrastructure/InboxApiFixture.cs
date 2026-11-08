using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Domain.InMemory;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>Một host chung (khóa ngẫu nhiên, đồng hồ điều khiển, store in-memory) cho các ca HTTP. Mỗi ca dùng người dùng mới nên không cần dọn dữ liệu.</summary>
public sealed class InboxApiFixture : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db = new();

    public InMemoryInboxStore Inbox { get; } = new();

    public ManualTimeProvider Time { get; } = new(TestData.Now);

    public string SigningKey { get; } = TokenForge.NewSigningKey(64); // 64 byte: đủ để token giả HS512 cùng khóa tạo được

    public NotificationApiFactory Factory { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _db.InitializeAsync();
        Factory = new NotificationApiFactory(_db.ConnectionString, SigningKey, Inbox, Time);
        Client = Factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _db.DisposeAsync();
    }

    public string Token(Guid? sub = null, string role = "user", TimeSpan? lifetime = null) =>
        TokenForge.Sign(SigningKey, TokenForge.Claims(sub, role), Time.GetUtcNow(), lifetime);

    public InboxEntry Add(Guid user, int minute = 0, string? payload = null, Guid? region = null, Guid? rule = null)
    {
        var entry = InboxData.Entry(TestData.Now.AddMinutes(minute), payload, region, rule);
        Inbox.Add(user, entry);
        return entry;
    }

    public Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token = null, string? json = null, string contentType = "application/json")
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        return Client.SendAsync(request);
    }

    public Task<HttpResponseMessage> Get(string path, string? token = null) => Send(HttpMethod.Get, path, token);

    public Task<HttpResponseMessage> Post(string path, string? token = null, string? json = null) => Send(HttpMethod.Post, path, token, json);
}

[CollectionDefinition("inbox-api")]
public sealed class InboxApiCollection : ICollectionFixture<InboxApiFixture>
{
}

public static class HttpResponseExtensions
{
    public static async Task<JsonElement> Json(this HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>Thân ProblemDetails bỏ <c>traceId</c> (khác nhau mỗi request) để so "giống hệt từng byte".</summary>
    public static async Task<string> BodyWithoutTraceId(this HttpResponseMessage response) =>
        Regex.Replace(await response.Content.ReadAsStringAsync(), "\"traceId\":\"[^\"]*\"", "\"traceId\":\"-\"");

    public static async Task<string> ProblemCode(this HttpResponseMessage response) =>
        (await response.Json()).GetProperty("type").GetString()!.Replace("https://envirowatch.local/problems/", string.Empty, StringComparison.Ordinal);
}
