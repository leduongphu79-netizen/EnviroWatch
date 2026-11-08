using System.Net;
using System.Net.Http.Headers;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Tiến trình THẬT (design §4.2). Ca từ chối khởi động trỏ vào đích không tồn tại; ca chạy được dùng database <c>notification_test_&lt;guid&gt;</c> và vhost
/// <c>envirowatch-test-&lt;guid&gt;</c> của riêng nó (bài học N17) — không bao giờ <c>notification_db</c>, vhost <c>/</c>. Cần <c>postgres</c> + <c>rabbitmq</c>.
/// </summary>
public class RealProcessStartupTests
{
    private const string Fatal = " FTL] ";

    public static TheoryData<string, string, string?> BadKeys() => new()
    {
        { "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES", "placeholder", null },
        { "change-me-please-use-a-32-plus-char-key", "placeholder", null },
        { "@@@@ this is not base64 @@@@ this is not base64 @@@@", "base64", null },
        { Convert.ToBase64String(Enumerable.Range(1, 16).Select(i => (byte)i).ToArray()), "byte", null },
        { Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()), "byte", null },
    };

    [Theory]
    [MemberData(nameof(BadKeys))]
    public async Task A_bad_key_means_exit_code_1_one_fatal_line_and_the_value_is_never_printed(string key, string reason, string? issuer)
    {
        var (exit, output, lines) = await NotificationProcess.RunToExitAsync(new Dictionary<string, string?>
        {
            ["Jwt__SigningKey"] = key,
            ["Jwt__Issuer"] = issuer ?? "envirowatch",
        });

        Assert.Equal(1, exit);
        Assert.Single(lines, l => l.Contains(Fatal, StringComparison.Ordinal));
        Assert.Contains("Jwt:SigningKey", output);
        Assert.Contains(reason, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(key, output);
        Assert.DoesNotContain("   at ", output);
    }

    [Fact]
    public async Task A_good_key_with_an_empty_issuer_is_refused()
    {
        var (exit, output, lines) = await NotificationProcess.RunToExitAsync(new Dictionary<string, string?>
        {
            ["Jwt__SigningKey"] = TokenForge.NewSigningKey(),
            ["Jwt__Issuer"] = " ",
        });

        Assert.Equal(1, exit);
        Assert.Single(lines, l => l.Contains(Fatal, StringComparison.Ordinal));
        Assert.Contains("Jwt:Issuer", output);
    }

    /// <summary>Không biết độ dài trước: HttpClient gửi Transfer-Encoding: chunked.</summary>
    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    }

    private static async Task WaitForConsumersAsync(RabbitMqTestVirtualHost vhost, string queue, NotificationProcess process)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
        while (DateTime.UtcNow < deadline)
        {
            if (await vhost.QueueHasConsumersAsync(queue))
            {
                return;
            }

            Assert.False(process.HasExited, process.Output);
            await Task.Delay(250);
        }

        throw new TimeoutException($"Queue '{queue}' has no consumer:\n{process.Output}");
    }

    [Fact]
    public async Task Empty_key_keeps_the_mail_path_running_and_turns_only_the_api_off()
    {
        var db = new PostgresTestDatabase();
        await db.InitializeAsync();
        await using var vhost = await RabbitMqTestVirtualHost.CreateAsync();
        try
        {
            await db.ExecAsync("DROP TABLE notification_deliveries; DROP TABLE notifications;");

            await using var process = NotificationProcess.Start(new Dictionary<string, string?>
            {
                ["Jwt__SigningKey"] = "",
                ["ConnectionStrings__Default"] = db.ConnectionString,
                ["RabbitMq__Host"] = RabbitMqTestVirtualHost.Host,
                ["RabbitMq__VirtualHost"] = vhost.Name,
            });

            var address = await process.WaitForListeningAddressAsync();
            await WaitForConsumersAsync(vhost, "notification-alerts", process);
            await WaitForConsumersAsync(vhost, "notification-user-subscriptions", process);

            using var http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/notifications")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/notifications/unread-count")).StatusCode);

            Assert.Single(process.Lines, l => l.Contains("Notification API disabled", StringComparison.Ordinal));
            Assert.DoesNotContain(process.Lines, l => l.Contains(Fatal, StringComparison.Ordinal));

            // Khối bootstrap sau Build() vẫn chạy trong tiến trình thật, TRƯỚC khi bus nhận message.
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'notifications'"));
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_good_key_turns_the_api_on_and_the_key_is_never_printed()
    {
        var db = new PostgresTestDatabase();
        await db.InitializeAsync();
        await using var vhost = await RabbitMqTestVirtualHost.CreateAsync();
        try
        {
            var key = TokenForge.NewSigningKey();
            await using var process = NotificationProcess.Start(new Dictionary<string, string?>
            {
                ["Jwt__SigningKey"] = key,
                ["ConnectionStrings__Default"] = db.ConnectionString,
                ["RabbitMq__Host"] = RabbitMqTestVirtualHost.Host,
                ["RabbitMq__VirtualHost"] = vhost.Name,
            });

            var address = await process.WaitForListeningAddressAsync();
            await WaitForConsumersAsync(vhost, "notification-alerts", process);

            using var http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/v1/notifications/unread-count")).StatusCode);

            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/notifications/unread-count");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + TokenForge.Sign(key, TokenForge.Claims(), DateTimeOffset.UtcNow));
            var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("\"unread\":0", await response.Content.ReadAsStringAsync());

            // Kestrel thật: giới hạn thân cho cả Content-Length lẫn chunked.
            var bearer = new AuthenticationHeaderValue("Bearer", TokenForge.Sign(key, TokenForge.Claims(), DateTimeOffset.UtcNow));
            var oversized = new byte[5000];
            foreach (var content in new HttpContent[] { new ByteArrayContent(oversized), new StreamContent(new NonSeekableStream(oversized)) })
            {
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                // Mỗi lần một kết nối mới: sau khi từ chối thân quá lớn Kestrel đóng kết nối.
                using var fresh = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
                using var post = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications/read-all") { Content = content };
                post.Headers.Authorization = bearer;
                var result = await fresh.SendAsync(post);
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, result.StatusCode);
                Assert.Contains("payload-too-large", await result.Content.ReadAsStringAsync());
            }

            Assert.DoesNotContain(process.Lines, l => l.Contains("Notification API disabled", StringComparison.Ordinal));
            Assert.DoesNotContain(key, process.Output);
        }
        finally
        {
            await db.DisposeAsync();
        }
    }
}
