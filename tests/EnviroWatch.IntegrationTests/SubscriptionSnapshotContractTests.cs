using System.Reflection;
using System.Text.Json;
using EnviroWatch.Contracts.Events;
using MassTransit.Serialization;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Hình dạng đông cứng của event đồng bộ subscription và hành vi của serializer MassTransit THẬT
/// (<see cref="SystemTextJsonMessageSerializer.Options"/>), là những giả định docs/subscription-sync-design.md §1.2 dựa vào.
/// </summary>
public class SubscriptionSnapshotContractTests
{
    private static readonly JsonSerializerOptions Options = SystemTextJsonMessageSerializer.Options;

    private static readonly Guid User = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Hanoi = Guid.Parse("b0000001-0000-4000-8000-000000000001");
    private static readonly Guid Rule = Guid.Parse("a1000001-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset When = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    private static T RoundTrip<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;

    [Fact]
    public void Snapshot_shape_is_frozen()
    {
        Assert.Equal(
            [
                ("UserId", typeof(Guid)), ("Version", typeof(long)), ("Active", typeof(bool)), ("Email", typeof(string)),
                ("DisplayName", typeof(string)), ("Subscriptions", typeof(IReadOnlyList<UserSubscriptionEntry>)),
                ("Timestamp", typeof(DateTimeOffset)),
            ],
            Parameters<UserSubscriptionsSnapshot>());
    }

    [Fact]
    public void Entry_shape_is_frozen()
    {
        Assert.Equal(
            [("RegionId", typeof(Guid)), ("MinSeverity", typeof(string)), ("RuleIds", typeof(IReadOnlyList<Guid>))],
            Parameters<UserSubscriptionEntry>());
    }

    [Fact]
    public void Email_display_name_and_rule_ids_are_declared_nullable()
    {
        var context = new NullabilityInfoContext();
        var snapshot = typeof(UserSubscriptionsSnapshot).GetConstructors().Single(c => c.GetParameters().Length == 7).GetParameters();
        var entry = typeof(UserSubscriptionEntry).GetConstructors().Single(c => c.GetParameters().Length == 3).GetParameters();

        Assert.Equal(NullabilityState.Nullable, context.Create(snapshot.Single(p => p.Name == "Email")).ReadState);
        Assert.Equal(NullabilityState.Nullable, context.Create(snapshot.Single(p => p.Name == "DisplayName")).ReadState);
        Assert.Equal(NullabilityState.Nullable, context.Create(entry.Single(p => p.Name == "RuleIds")).ReadState);
        Assert.Equal(NullabilityState.NotNull, context.Create(snapshot.Single(p => p.Name == "Subscriptions")).ReadState);
        Assert.Equal(NullabilityState.NotNull, context.Create(entry.Single(p => p.Name == "MinSeverity")).ReadState);
    }

    [Fact]
    public void Null_rule_ids_stay_null_through_the_masstransit_serializer()
    {
        var copy = RoundTrip(new UserSubscriptionsSnapshot(
            User, 7, true, "a@test.invalid", "A", [new UserSubscriptionEntry(Hanoi, "warning", null)], When));

        // null biến thành [] thì validator sẽ bỏ cả mục "mọi luật" (design §3.4).
        Assert.Null(Assert.Single(copy.Subscriptions).RuleIds);
    }

    [Fact]
    public void Rule_ids_values_survive_the_masstransit_serializer()
    {
        var copy = RoundTrip(new UserSubscriptionEntry(Hanoi, "critical", [Rule]));

        Assert.Equal([Rule], copy.RuleIds);
        Assert.Equal("critical", copy.MinSeverity);
        Assert.Equal(Hanoi, copy.RegionId);
    }

    [Fact]
    public void Empty_rule_ids_stay_empty_and_are_not_turned_into_null()
    {
        var copy = RoundTrip(new UserSubscriptionEntry(Hanoi, "warning", []));

        // Hai nghĩa khác nhau: [] là dữ liệu sai (bỏ mục), null là mọi luật.
        Assert.NotNull(copy.RuleIds);
        Assert.Empty(copy.RuleIds!);
    }

    [Fact]
    public void All_snapshot_fields_survive_the_masstransit_serializer()
    {
        var original = new UserSubscriptionsSnapshot(
            User, long.MaxValue, true, "a@test.invalid", "Nguyễn A", [new UserSubscriptionEntry(Hanoi, "warning", [Rule])], When);

        var copy = RoundTrip(original);

        Assert.Equal(original.UserId, copy.UserId);
        Assert.Equal(original.Version, copy.Version);
        Assert.Equal(original.Active, copy.Active);
        Assert.Equal(original.Email, copy.Email);
        Assert.Equal(original.DisplayName, copy.DisplayName);
        Assert.Equal(original.Timestamp, copy.Timestamp);
        Assert.Equal([Rule], Assert.Single(copy.Subscriptions).RuleIds);
    }

    [Fact]
    public void Inactive_snapshot_keeps_null_email_and_empty_list()
    {
        var copy = RoundTrip(new UserSubscriptionsSnapshot(User, 2, false, null, null, [], When));

        Assert.False(copy.Active);
        Assert.Null(copy.Email);
        Assert.Null(copy.DisplayName);
        Assert.Empty(copy.Subscriptions);
    }

    [Fact]
    public void Unknown_fields_are_ignored()
    {
        const string json = """
            {"userId":"11111111-1111-4111-8111-111111111111","version":3,"active":true,"email":"a@test.invalid","displayName":"A",
             "subscriptions":[{"regionId":"b0000001-0000-4000-8000-000000000001","minSeverity":"warning","ruleIds":null,"futureEntryField":{"x":1}}],
             "timestamp":"2026-11-08T10:00:00+00:00","emailVerifiedInFuture":true,"anotherOne":[1,2,3]}
            """;

        var copy = JsonSerializer.Deserialize<UserSubscriptionsSnapshot>(json, Options)!;

        Assert.Equal(3, copy.Version);
        Assert.Null(Assert.Single(copy.Subscriptions).RuleIds);
    }

    [Fact]
    public void Absent_nullable_fields_get_null()
    {
        // Message của bản publisher cũ hơn (design §1.2 mục 2): thiếu trường thì nhận mặc định, không ném.
        const string json = """
            {"userId":"11111111-1111-4111-8111-111111111111","version":3,"active":false,"subscriptions":[],"timestamp":"2026-11-08T10:00:00+00:00"}
            """;

        var copy = JsonSerializer.Deserialize<UserSubscriptionsSnapshot>(json, Options)!;

        Assert.Null(copy.Email);
        Assert.Null(copy.DisplayName);
    }

    [Fact]
    public void Absent_rule_ids_mean_null()
    {
        const string json = """{"regionId":"b0000001-0000-4000-8000-000000000001","minSeverity":"warning"}""";

        Assert.Null(JsonSerializer.Deserialize<UserSubscriptionEntry>(json, Options)!.RuleIds);
    }

    private static (string, Type)[] Parameters<T>() =>
        typeof(T).GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First()
            .GetParameters()
            .Select(p => (p.Name!, p.ParameterType))
            .ToArray();
}
