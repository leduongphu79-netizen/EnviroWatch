using System.Text.Json;
using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Subscriptions;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using MassTransit.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using IdentityRules = EnviroWatch.Identity.Api.Domain.Rules.AlertRuleCatalog;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Đầu phát (Identity) và đầu nhận (Notification) phải hiểu nhau: mọi thứ Identity gửi hợp lệ thì Notification giữ nguyên, không mất mục nào
/// (docs/subscription-sync-design.md §4.3). Có một ca đi trọn đường trên Postgres thật (database riêng <c>notification_test_&lt;guid&gt;</c>,
/// DROP khi xong); cần <c>docker compose up -d postgres</c>.
/// </summary>
public sealed class SubscriptionSyncCrossCheckTests : IAsyncLifetime
{
    private const string Server = "Host=localhost;Port=5432;Username=postgres;Password=postgres";

    private static readonly JsonSerializerOptions Wire = SystemTextJsonMessageSerializer.Options;
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Hanoi = RegionCatalog.FindBySlug("hanoi")!.Id;

    private readonly string _database = $"notification_test_{Guid.NewGuid():N}";
    private NpgsqlDataSource _db = null!;

    private string Connection => new NpgsqlConnectionStringBuilder(Server) { Database = _database }.ConnectionString;

    public async Task InitializeAsync()
    {
        await AdminAsync($"CREATE DATABASE \"{_database}\"");
        _db = NpgsqlDataSource.Create(Connection);
        await using var context = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().UseNpgsql(Connection).Options);
        await NotificationDbBootstrapper.EnsureSchemaAsync(context);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await DropDatabaseBestEffortAsync();
    }

    /// <summary>
    /// Dọn dẹp best-effort: lỗi khi DROP (timeout, kết nối chen vào) KHÔNG được làm đỏ lượt test. Thử 3 lần (chờ 1 s, 2 s);
    /// vẫn lỗi thì ghi một dòng cảnh báo ra stderr (tên database + SQLSTATE, không có chuỗi kết nối) và bỏ qua.
    /// Database sót mang đúng mẫu <c>notification_test_&lt;guid&gt;</c>, dọn tay theo mẫu đó.
    /// </summary>
    private async Task DropDatabaseBestEffortAsync()
    {
        // Chỉ pool của chính database test; không đụng pool của test khác đang chạy song song.
        await using (var pooled = new NpgsqlConnection(Connection))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        TimeSpan[] waits = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await AdminAsync($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)");
                return;
            }
            catch (NpgsqlException) when (attempt <= waits.Length)
            {
                await Task.Delay(waits[attempt - 1]);
            }
            catch (NpgsqlException ex)
            {
                var detail = ex is PostgresException pg ? $"SQLSTATE {pg.SqlState}: {pg.MessageText}" : $"SQLSTATE none ({ex.GetType().Name})";
                Console.Error.WriteLine($"WARNING test cleanup: could not drop database {_database} after {attempt} attempts, {detail}");
                return;
            }
        }
    }

    private static async Task AdminAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server) { Database = "postgres", Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static UserSubscriptionsSnapshot OverTheWire(UserSubscriptionsSnapshot snapshot) =>
        JsonSerializer.Deserialize<UserSubscriptionsSnapshot>(JsonSerializer.Serialize(snapshot, Wire), Wire)!;

    private static PendingUser User(Guid id, params PendingSubscription[] subscriptions) =>
        new(id, "sync-check@test.invalid", "Sync Check", AccountStatus.Active, 9, subscriptions);

    private static AlertNotice NoticeFor(AlertRuleInfo rule)
    {
        var condition = rule.Conditions[0];
        return AlertNoticeFactory.From(new AlertTriggered(Hanoi, rule.Id, rule.Severity, condition.Metric, condition.Threshold + 1, condition.Threshold, Now), Now).Notice!;
    }

    [Theory]
    [InlineData("warning")]
    [InlineData("critical")]
    [InlineData("info")]
    [InlineData("Warning")]
    [InlineData("")]
    public void Both_sides_agree_on_the_set_of_severities(string severity)
    {
        Assert.Equal(Severity.IsValid(severity), AlertSeverity.IsKnown(severity));
    }

    [Fact]
    public void Every_region_and_rule_identity_can_send_survives_notification_validation_untouched()
    {
        var subscriptions = RegionCatalog.All
            .Select((region, i) => new PendingSubscription(
                region.Id,
                i % 2 == 0 ? Severity.Warning : Severity.Critical,
                i % 12 == 11 ? null : [IdentityRules.All[i % 12].Id],
                true))
            .ToArray();

        var snapshot = OverTheWire(SnapshotFactory.From(User(Guid.NewGuid(), subscriptions), Now));
        var validation = SnapshotValidator.Validate(snapshot);

        Assert.Empty(validation.Dropped);
        Assert.Equal(RegionCatalog.All.Count, validation.Plan!.Entries.Count);
        foreach (var sent in snapshot.Subscriptions)
        {
            var kept = validation.Plan.Entries.Single(e => e.RegionId == sent.RegionId);
            Assert.Equal(sent.MinSeverity, kept.MinSeverity);
            Assert.Equal(sent.RuleIds, kept.RuleIds);
        }
    }

    [Fact]
    public void All_eleven_rule_ids_at_once_survive_validation()
    {
        var all = IdentityRules.All.Select(r => r.Id).ToArray();

        var validation = SnapshotValidator.Validate(OverTheWire(SnapshotFactory.From(User(Guid.NewGuid(), new PendingSubscription(Hanoi, Severity.Warning, all, true)), Now)));

        Assert.Empty(validation.Dropped);
        Assert.Equal(all, Assert.Single(validation.Plan!.Entries).RuleIds);
    }

    [Fact]
    public void Disabled_user_reaches_notification_as_nothing_to_send()
    {
        var pending = new PendingUser(Guid.NewGuid(), "off@test.invalid", "Off", AccountStatus.Disabled, 3, [new PendingSubscription(Hanoi, Severity.Warning, null, true)]);

        var snapshot = OverTheWire(SnapshotFactory.From(pending, Now));
        var validation = SnapshotValidator.Validate(snapshot);

        Assert.Null(snapshot.Email);
        Assert.Empty(validation.Dropped);
        Assert.Empty(validation.Plan!.Entries);
    }

    [Fact]
    public async Task Null_rule_ids_travel_the_whole_path_and_mean_every_rule()
    {
        var user = Guid.NewGuid();

        // Identity dựng snapshot → serializer MassTransit thật → validator → ghi DB → nguồn đọc của luồng cảnh báo → chọn người nhận.
        var snapshot = OverTheWire(SnapshotFactory.From(User(user, new PendingSubscription(Hanoi, Severity.Warning, null, true)), Now));
        Assert.Null(Assert.Single(snapshot.Subscriptions).RuleIds);

        var validation = SnapshotValidator.Validate(snapshot);
        Assert.Empty(validation.Dropped);
        Assert.Null(Assert.Single(validation.Plan!.Entries).RuleIds);

        Assert.True((await new PostgresSubscriptionSyncStore(_db).ApplyAsync(validation.Plan, Now, default)).Applied);

        await using (var column = _db.CreateCommand($"SELECT rule_ids IS NULL FROM subscriptions WHERE user_id = '{user}'"))
        {
            Assert.True((bool)(await column.ExecuteScalarAsync())!); // SQL NULL, không phải mảng rỗng
        }

        var subscriptions = await new PostgresSubscriptionSource(_db).GetEnabledForRegionAsync(Hanoi, default);
        Assert.Null(Assert.Single(subscriptions).RuleIds);

        foreach (var rule in AlertRuleDisplay.All)
        {
            Assert.Single(RecipientSelector.Select(NoticeFor(rule), subscriptions));
        }
    }

    [Fact]
    public async Task Specific_rule_ids_travel_the_whole_path_and_match_only_those_rules()
    {
        var user = Guid.NewGuid();
        var chosen = IdentityRules.FindByCode("aqi-unhealthy")!.Id;

        var validation = SnapshotValidator.Validate(OverTheWire(SnapshotFactory.From(User(user, new PendingSubscription(Hanoi, Severity.Warning, [chosen], true)), Now)));
        await new PostgresSubscriptionSyncStore(_db).ApplyAsync(validation.Plan!, Now, default);

        var subscriptions = await new PostgresSubscriptionSource(_db).GetEnabledForRegionAsync(Hanoi, default);

        foreach (var rule in AlertRuleDisplay.All)
        {
            Assert.Equal(rule.Id == chosen ? 1 : 0, RecipientSelector.Select(NoticeFor(rule), subscriptions).Count);
        }
    }
}
