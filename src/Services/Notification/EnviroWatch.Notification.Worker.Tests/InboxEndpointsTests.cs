using System.Net;
using System.Reflection;
using System.Text.Json;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Hành vi bốn endpoint qua HTTP (design §1, §2), store in-memory.</summary>
[Collection("inbox-api")]
public sealed class InboxEndpointsTests
{
    private const string List = "/api/v1/notifications";
    private const string Count = "/api/v1/notifications/unread-count";
    private const string ReadAll = "/api/v1/notifications/read-all";

    private readonly InboxApiFixture _f;
    private readonly Guid _user = Guid.NewGuid();
    private readonly string _token;

    public InboxEndpointsTests(InboxApiFixture f)
    {
        _f = f;
        _f.Time.Set(TestData.Now);
        _token = _f.Token(_user);
    }

    private static string Read(Guid id) => $"/api/v1/notifications/{id}/read";

    private static string[] Ids(JsonElement body) => body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!).ToArray();

    private static string[] Keys(JsonElement e) => e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    // ---------- danh sách ----------

    [Fact]
    public async Task Item_has_exactly_the_whitelisted_shape_and_values()
    {
        var entry = _f.Add(_user, 5);

        var response = await _f.Get(List, _token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Json();
        Assert.Equal(new[] { "items", "nextCursor" }, Keys(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);

        var item = body.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(
            new[] { "advice", "body", "conditions", "createdAt", "id", "kind", "readAt", "region", "rule", "severity", "since", "title" },
            Keys(item));
        Assert.Equal(new[] { "country", "name", "slug" }, Keys(item.GetProperty("region")));
        Assert.Equal(new[] { "code", "id", "name" }, Keys(item.GetProperty("rule")));
        var condition = item.GetProperty("conditions").EnumerateArray().Single();
        Assert.Equal(new[] { "comparator", "metric", "name", "threshold", "unit", "value" }, Keys(condition));

        Assert.Equal(entry.Id.ToString(), item.GetProperty("id").GetString());
        Assert.Equal("single", item.GetProperty("kind").GetString());
        Assert.Equal("warning", item.GetProperty("severity").GetString());
        Assert.Equal(entry.Title, item.GetProperty("title").GetString());
        Assert.Equal(entry.Body, item.GetProperty("body").GetString());
        Assert.Equal("hanoi", item.GetProperty("region").GetProperty("slug").GetString());
        Assert.Equal("aqi-unhealthy", item.GetProperty("rule").GetProperty("code").GetString());
        Assert.Equal(162, condition.GetProperty("value").GetDouble());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("readAt").ValueKind);
    }

    [Fact]
    public async Task Timestamps_are_utc_with_a_z_suffix()
    {
        _f.Add(_user);
        var item = (await (await _f.Get(List, _token)).Json()).GetProperty("items").EnumerateArray().Single();
        Assert.EndsWith("Z", item.GetProperty("createdAt").GetString(), StringComparison.Ordinal);
        Assert.EndsWith("Z", item.GetProperty("since").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Newest_first_and_only_mine()
    {
        var older = _f.Add(_user, 1);
        var newer = _f.Add(_user, 2);
        _f.Add(Guid.NewGuid(), 3);

        Assert.Equal(new[] { newer.Id.ToString(), older.Id.ToString() }, Ids(await (await _f.Get(List, _token)).Json()));
    }

    [Fact]
    public async Task Default_limit_is_20_and_50_is_allowed()
    {
        for (var i = 0; i < 60; i++)
        {
            _f.Add(_user, i);
        }

        Assert.Equal(20, Ids(await (await _f.Get(List, _token)).Json()).Length);
        Assert.Equal(50, Ids(await (await _f.Get(List + "?limit=50", _token)).Json()).Length);
        Assert.Single(Ids(await (await _f.Get(List + "?limit=1", _token)).Json()));
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=51")]
    [InlineData("limit=-1")]
    [InlineData("limit=%2B5")]
    [InlineData("limit=abc")]
    [InlineData("limit=")]
    [InlineData("limit=1.5")]
    [InlineData("limit=999999999999")]
    [InlineData("limit=5&limit=6")]
    public async Task Bad_limit_is_400(string query)
    {
        var response = await _f.Get(List + "?" + query, _token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-limit", await response.ProblemCode());
    }

    [Theory]
    [InlineData("unread=yes")]
    [InlineData("unread=TRUE")]
    [InlineData("unread=")]
    [InlineData("unread=1")]
    [InlineData("unread=true&unread=false")]
    public async Task Bad_unread_is_400(string query)
    {
        var response = await _f.Get(List + "?" + query, _token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-unread", await response.ProblemCode());
    }

    [Theory]
    [InlineData("cursor=")]
    [InlineData("cursor=junk")]
    [InlineData("cursor=%00")]
    [InlineData("cursor=a&cursor=b")]
    public async Task Bad_cursor_is_400_and_the_input_is_not_echoed(string query)
    {
        var response = await _f.Get(List + "?" + query, _token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-cursor", await response.ProblemCode());
        Assert.DoesNotContain("junk", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unread_filter_and_false_value()
    {
        var read = _f.Add(_user, 1);
        var unread = _f.Add(_user, 2);
        await _f.Post(Read(read.Id), _token);

        Assert.Equal(new[] { unread.Id.ToString() }, Ids(await (await _f.Get(List + "?unread=true", _token)).Json()));
        Assert.Equal(2, Ids(await (await _f.Get(List + "?unread=false", _token)).Json()).Length);
    }

    [Fact]
    public async Task Cursor_walk_visits_everything_once_even_when_new_items_arrive()
    {
        var expected = Enumerable.Range(0, 7).Select(i => _f.Add(_user, i)).Reverse().Select(e => e.Id.ToString()).ToList();
        var seen = new List<string>();
        string? cursor = null;

        for (var page = 0; page < 10; page++)
        {
            var url = List + "?limit=3" + (cursor is null ? string.Empty : "&cursor=" + cursor);
            var body = await (await _f.Get(url, _token)).Json();
            seen.AddRange(Ids(body));
            var next = body.GetProperty("nextCursor");
            if (next.ValueKind == JsonValueKind.Null)
            {
                cursor = null;
                break;
            }

            cursor = next.GetString();
            _f.Add(_user, 1000 + page); // đến giữa chừng, xếp trên đầu: không được làm lệch các trang sau
        }

        Assert.Null(cursor);
        Assert.Equal(expected, seen);
    }

    [Fact]
    public async Task Forged_cursor_cannot_reach_other_users()
    {
        var mine = _f.Add(_user, 1);
        var other = _f.Add(Guid.NewGuid(), 5);

        var cursor = new InboxCursor(other.CreatedAt.AddMinutes(1), Guid.NewGuid()).Encode();
        Assert.Equal(new[] { mine.Id.ToString() }, Ids(await (await _f.Get(List + "?cursor=" + cursor, _token)).Json()));
    }

    // ---------- đếm ----------

    [Fact]
    public async Task Unread_count_shape_and_value()
    {
        _f.Add(_user, 1);
        var read = _f.Add(_user, 2);
        _f.Add(Guid.NewGuid(), 3);
        await _f.Post(Read(read.Id), _token);

        var body = await (await _f.Get(Count, _token)).Json();

        Assert.Equal(new[] { "capped", "unread" }, Keys(body));
        Assert.Equal(1, body.GetProperty("unread").GetInt32());
        Assert.False(body.GetProperty("capped").GetBoolean());
    }

    [Fact]
    public async Task Unread_count_reports_the_cap()
    {
        for (var i = 0; i < 1001; i++)
        {
            _f.Add(_user, i);
        }

        var body = await (await _f.Get(Count, _token)).Json();
        Assert.Equal(1000, body.GetProperty("unread").GetInt32());
        Assert.True(body.GetProperty("capped").GetBoolean());
    }

    // ---------- đánh dấu một ----------

    [Fact]
    public async Task Mark_read_returns_the_item_with_read_at_and_is_idempotent()
    {
        var entry = _f.Add(_user);
        _f.Time.Set(TestData.Now.AddMinutes(1));

        var first = await _f.Post(Read(entry.Id), _token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstReadAt = (await first.Json()).GetProperty("readAt").GetString();
        Assert.NotNull(firstReadAt);

        _f.Time.Set(TestData.Now.AddMinutes(10));
        var second = await _f.Post(Read(entry.Id), _token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(firstReadAt, (await second.Json()).GetProperty("readAt").GetString());
    }

    [Fact]
    public async Task Mark_read_needs_no_body_and_ignores_one()
    {
        var entry = _f.Add(_user);
        Assert.Equal(HttpStatusCode.OK, (await _f.Post(Read(entry.Id), _token, "{\"anything\":1}")).StatusCode);
    }

    public static TheoryData<string> NotMineIds => new()
    {
        "/api/v1/notifications/00000000-0000-4000-8000-00000000ffff/read",
        "/api/v1/notifications/not-a-guid/read",
        "/api/v1/notifications/0B1C2D3E00004000800000000000ABCD/read",
        "/api/v1/notifications/%7B0b1c2d3e-0000-4000-8000-000000000001%7D/read",
    };

    [Theory]
    [MemberData(nameof(NotMineIds))]
    public async Task Unknown_or_malformed_id_is_404(string path)
    {
        var response = await _f.Post(path, _token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("notification-not-found", await response.ProblemCode());
    }

    // ---------- đánh dấu tất cả ----------

    private static string UpTo(object id) => $$"""{"upTo":"{{id}}"}""";

    [Fact]
    public async Task Read_all_marks_up_to_the_anchor_and_reports_how_many()
    {
        var older = _f.Add(_user, 1);
        var anchor = _f.Add(_user, 2);
        var arrivedLater = _f.Add(_user, 3);

        var response = await _f.Post(ReadAll, _token, UpTo(anchor.Id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Json();
        Assert.Equal(new[] { "marked" }, Keys(body));
        Assert.Equal(2, body.GetProperty("marked").GetInt32());

        var unread = await (await _f.Get(List + "?unread=true", _token)).Json();
        Assert.Equal(new[] { arrivedLater.Id.ToString() }, Ids(unread));
        Assert.NotEqual(older.Id, arrivedLater.Id);
    }

    [Fact]
    public async Task Read_all_with_an_unknown_id_a_foreign_id_or_a_malformed_id_gives_the_same_404()
    {
        var foreign = _f.Add(Guid.NewGuid());
        var mine = _f.Add(_user);

        var unknown = await _f.Post(ReadAll, _token, UpTo(Guid.NewGuid()));
        var theirs = await _f.Post(ReadAll, _token, UpTo(foreign.Id));
        var malformed = await _f.Post(ReadAll, _token, UpTo("not-a-guid"));

        foreach (var r in new[] { unknown, theirs, malformed })
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        }

        var body = await unknown.BodyWithoutTraceId();
        Assert.Equal(body, await theirs.BodyWithoutTraceId());
        Assert.Equal(body, await malformed.BodyWithoutTraceId());

        Assert.Equal(1, (await (await _f.Get(Count, _token)).Json()).GetProperty("unread").GetInt32());
        Assert.NotEqual(foreign.Id, mine.Id);
    }

    public static TheoryData<string?> BadBodies => new()
    {
        null,
        "",
        "not json",
        "[]",
        "{}",
        "\"text\"",
        """{"upTo":5}""",
        """{"upTo":null}""",
        """{"UPTO":"0b1c2d3e-0000-4000-8000-000000000001"}""",
    };

    [Theory]
    [MemberData(nameof(BadBodies))]
    public async Task Read_all_with_a_missing_or_broken_body_is_400_and_marks_nothing(string? json)
    {
        _f.Add(_user);

        var response = await _f.Post(ReadAll, _token, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-request", await response.ProblemCode());
        Assert.Equal(1, (await (await _f.Get(Count, _token)).Json()).GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Read_all_with_a_non_json_content_type_is_400()
    {
        var entry = _f.Add(_user);
        var response = await _f.Send(HttpMethod.Post, ReadAll, _token, UpTo(entry.Id), "text/plain");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Read_all_with_a_body_over_the_limit_is_413()
    {
        var entry = _f.Add(_user);
        var padded = $$"""{"upTo":"{{entry.Id}}","x":"{{new string('a', 5000)}}"}""";

        var response = await _f.Post(ReadAll, _token, padded);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("payload-too-large", await response.ProblemCode());
        Assert.Equal(1, (await (await _f.Get(Count, _token)).Json()).GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Read_all_with_a_body_at_the_limit_is_accepted()
    {
        var entry = _f.Add(_user);
        var prefix = $$"""{"upTo":"{{entry.Id}}","x":"{{""}}""";
        var padded = prefix + new string('a', 4096 - prefix.Length - 2) + "\"}";
        Assert.Equal(4096, System.Text.Encoding.UTF8.GetByteCount(padded));

        Assert.Equal(HttpStatusCode.OK, (await _f.Post(ReadAll, _token, padded)).StatusCode);
    }

    // ---------- IDOR ----------

    [Fact]
    public async Task A_cannot_read_mark_or_count_what_belongs_to_B_and_the_404_is_byte_identical()
    {
        var b = Guid.NewGuid();
        var entryB = _f.Add(b, 1);

        Assert.Empty(Ids(await (await _f.Get(List, _token)).Json()));
        Assert.Equal(0, (await (await _f.Get(Count, _token)).Json()).GetProperty("unread").GetInt32());

        var theirs = await _f.Post(Read(entryB.Id), _token);
        var missing = await _f.Post(Read(Guid.NewGuid()), _token);
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);
        Assert.Equal(await missing.BodyWithoutTraceId(), await theirs.BodyWithoutTraceId());

        Assert.Equal(1, (await (await _f.Get(Count, _f.Token(b))).Json()).GetProperty("unread").GetInt32());
    }

    [Theory]
    [InlineData("?userId={0}")]
    [InlineData("?user_id={0}&sub={0}")]
    public async Task A_user_id_in_the_query_is_ignored(string query)
    {
        var victim = Guid.NewGuid();
        _f.Add(victim);
        Assert.Empty(Ids(await (await _f.Get(List + string.Format(System.Globalization.CultureInfo.InvariantCulture, query, victim), _token)).Json()));
    }

    [Fact]
    public async Task A_user_id_in_the_body_is_ignored()
    {
        var victim = Guid.NewGuid();
        _f.Add(victim, 1);
        var mine = _f.Add(_user, 2);

        var response = await _f.Post(ReadAll, _token, $$"""{"upTo":"{{mine.Id}}","userId":"{{victim}}","user_id":"{{victim}}"}""");

        Assert.Equal(1, (await response.Json()).GetProperty("marked").GetInt32());
        Assert.Equal(1, (await (await _f.Get(Count, _f.Token(victim))).Json()).GetProperty("unread").GetInt32());
    }

    [Fact]
    public void Every_store_method_takes_the_user_first()
    {
        var methods = typeof(IInboxStore).GetMethods(BindingFlags.Public | BindingFlags.Instance);
        Assert.NotEmpty(methods);
        Assert.All(methods, m =>
        {
            var first = m.GetParameters()[0];
            Assert.Equal(typeof(Guid), first.ParameterType);
            Assert.Equal("userId", first.Name);
        });
    }

    [Fact]
    public void The_read_model_carries_no_user_or_subscription_id()
    {
        var names = typeof(InboxEntry).GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain("UserId", names);
        Assert.DoesNotContain("SubscriptionId", names);
        Assert.DoesNotContain("SourceMessageId", names);
    }

    // ---------- giới hạn token_version (design §4.5) ----------

    /// <summary>
    /// CHỨNG MINH giới hạn đã chấp nhận (câu 16): Notification không biết <c>token_version</c>, nên token mang <c>tv</c> cũ vẫn dùng được tới khi hết hạn — và chỉ cho dữ liệu của chính chủ token.
    /// </summary>
    [Fact]
    public async Task A_revoked_token_keeps_working_only_for_its_owner_until_it_expires()
    {
        var entry = _f.Add(_user);
        var foreign = _f.Add(Guid.NewGuid());
        var staleClaims = TokenForge.Claims(_user);
        staleClaims["tv"] = 1;
        var stale = TokenForge.Sign(_f.SigningKey, staleClaims, TestData.Now, TimeSpan.FromMinutes(15));
        staleClaims["tv"] = 999;
        var current = TokenForge.Sign(_f.SigningKey, staleClaims, TestData.Now, TimeSpan.FromMinutes(15));

        Assert.Equal(new[] { entry.Id.ToString() }, Ids(await (await _f.Get(List, stale)).Json()));
        Assert.Equal(new[] { entry.Id.ToString() }, Ids(await (await _f.Get(List, current)).Json()));
        Assert.Equal(HttpStatusCode.NotFound, (await _f.Post(Read(foreign.Id), stale)).StatusCode);

        _f.Time.Set(TestData.Now.AddMinutes(15).AddSeconds(30));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.Get(List, stale)).StatusCode);
    }

    [Fact]
    public async Task Every_api_response_is_not_cacheable_and_not_sniffable()
    {
        foreach (var response in new[]
        {
            await _f.Get(List, _token),
            await _f.Get(Count, _token),
            await _f.Post(Read(Guid.NewGuid()), _token),
            await _f.Get(List + "?limit=0", _token),
        })
        {
            Assert.True(response.Headers.CacheControl?.NoStore, response.RequestMessage?.RequestUri?.ToString());
            Assert.Contains("no-cache", response.Headers.Pragma.Select(p => p.Name));
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        }
    }
}
