using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Đường thật trên Postgres: consumer (lõi xử lý) ghi, API đọc — không qua store giả. Database test, không bao giờ <c>notification_db</c>.</summary>
[Collection("postgres")]
public sealed class InboxEndToEndTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;
    private readonly string _key = TokenForge.NewSigningKey();

    public InboxEndToEndTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private NotificationTestHost NewMailHost() =>
        new(store: new PostgresNotificationStore(_db.DataSource), source: new PostgresSubscriptionSource(_db.DataSource));

    private async Task<JsonElement> ListAsync(NotificationApiFactory factory, Guid user, string query = "")
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenForge.Sign(_key, TokenForge.Claims(user), DateTimeOffset.UtcNow));
        var response = await client.GetAsync("/api/v1/notifications" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Json();
    }

    [Fact]
    public async Task A_notification_written_by_the_mail_path_is_served_with_the_expected_content()
    {
        await NewMailHost().HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));
        using var factory = new NotificationApiFactory(_db.ConnectionString, _key);

        var body = await ListAsync(factory, TestData.Alice.UserId);

        var item = body.GetProperty("items").EnumerateArray().Single();
        Assert.Equal("composite", item.GetProperty("kind").GetString());
        Assert.Equal("respiratory-risk", item.GetProperty("rule").GetProperty("code").GetString());
        Assert.Equal("Hanoi", item.GetProperty("region").GetProperty("name").GetString());
        Assert.Equal(new[] { "aqi", "humidity" }, item.GetProperty("conditions").EnumerateArray().Select(c => c.GetProperty("metric").GetString()));
        Assert.Equal(TestData.RespiratoryAdvice, item.GetProperty("advice").GetString());
        Assert.Equal(TestData.Since, item.GetProperty("since").GetDateTimeOffset());

        var raw = body.ToString();
        Assert.DoesNotContain(TestData.Alice.Email, raw);
        Assert.DoesNotContain(TestData.Alice.UserId.ToString(), raw);
        Assert.DoesNotContain(TestData.Alice.Id.ToString(), raw);
    }

    [Fact]
    public async Task Other_recipients_of_the_same_alert_each_see_only_their_own_row()
    {
        await NewMailHost().HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));
        using var factory = new NotificationApiFactory(_db.ConnectionString, _key);

        var alice = (await ListAsync(factory, TestData.Alice.UserId)).GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString();
        var em = (await ListAsync(factory, TestData.Em.UserId)).GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString();

        Assert.NotEqual(alice, em);
        Assert.Empty((await ListAsync(factory, TestData.Chi.UserId)).GetProperty("items").EnumerateArray());
    }

    /// <summary>Cooldown chỉ chặn mail; thông báo in-app vẫn phải có (ràng buộc đã chốt).</summary>
    [Fact]
    public async Task A_notification_whose_email_was_suppressed_is_still_listed()
    {
        var host = NewMailHost();
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(-30))));
        host.Time.Advance(TimeSpan.FromMinutes(10));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        Assert.True(await _db.ScalarAsync<long>("SELECT count(*) FROM notification_deliveries WHERE status = 'suppressed'") > 0);

        using var factory = new NotificationApiFactory(_db.ConnectionString, _key);
        var items = (await ListAsync(factory, TestData.Alice.UserId)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task Marking_read_is_written_to_the_real_table_and_changes_the_unread_filter()
    {
        await NewMailHost().HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));
        using var factory = new NotificationApiFactory(_db.ConnectionString, _key);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenForge.Sign(_key, TokenForge.Claims(TestData.Alice.UserId), DateTimeOffset.UtcNow));

        var id = (await ListAsync(factory, TestData.Alice.UserId)).GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString();
        var response = await client.PostAsync($"/api/v1/notifications/{id}/read", new StringContent(string.Empty, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1L, await _db.ScalarAsync<long>($"SELECT count(*) FROM notifications WHERE id = '{id}' AND read_at IS NOT NULL"));
        Assert.Empty((await ListAsync(factory, TestData.Alice.UserId, "?unread=true")).GetProperty("items").EnumerateArray());
    }
}
