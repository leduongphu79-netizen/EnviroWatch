using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Alert.Worker.Domain.InMemory;
using EnviroWatch.Alert.Worker.Messaging;
using EnviroWatch.Alert.Worker.Tests.Infrastructure;
using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Metrics;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Integration test đi qua RabbitMQ THẬT (container <c>envirowatch-rabbitmq</c> của
/// docker-compose.yml). Dùng store in-memory để không cần Postgres.
/// </summary>
/// <remarks>
/// Chạy trong virtual host RIÊNG (<see cref="RabbitMqTestVirtualHost"/>, tạo mới mỗi lần chạy và xóa khi
/// xong) nên exchange <c>MeasurementRecorded</c>/<c>AlertTriggered</c> của test tách hẳn khỏi vhost <c>/</c>
/// mà alert-worker đang dùng — chạy được cả khi container đang chạy (QUY TẮC 4). Queue vẫn có hậu tố
/// riêng + AutoDelete.
/// </remarks>
[Collection("rabbitmq")]
public class RabbitMqAlertFlowTests : IAsyncLifetime
{
    private const string Host = RabbitMqTestVirtualHost.Host;
    private const string User = RabbitMqTestVirtualHost.User;
    private const string Pass = RabbitMqTestVirtualHost.Pass;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private readonly string _virtualHost;
    private readonly string _suffix = $"test-{Guid.NewGuid():N}"[..16];

    public RabbitMqAlertFlowTests(RabbitMqTestVirtualHost vhost)
    {
        _virtualHost = vhost.VirtualHost;
    }
    private readonly InMemoryActiveAlertStore _alerts = new();
    private readonly AlertOptions _options = new();
    private readonly CollectedMessages _collected = new();

    private ServiceProvider _provider = null!;
    private IBusControl _bus = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();

        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));

        // Store là singleton để trạng thái sống qua nhiều message.
        services.AddSingleton(_options);
        services.AddSingleton(_collected);
        services.AddSingleton<IAlertEvaluator>(_ => new AlertEvaluator());
        services.AddSingleton<IActiveAlertStore>(_alerts);
        services.AddSingleton<IAlertHistoryStore, NullAlertHistoryStore>();
        services.AddSingleton<IRegionReadingStore>(_ => new InMemoryRegionReadingStore(_options));

        // Phải là Scoped như trong Program.cs: MassTransitAlertSink cần IPublishEndpoint,
        // mà MassTransit đăng ký IPublishEndpoint ở scope của từng message.
        services.AddScoped<AlertStateTracker>();
        services.AddScoped<IAlertSink, MassTransitAlertSink>();
        services.AddScoped<AlertProcessingService>();

        services.AddMassTransit(x =>
        {
            x.AddConsumer<MeasurementRecordedConsumer>();
            x.AddConsumer<AlertTriggeredCollector>();
            x.AddConsumer<CompositeAlertTriggeredCollector>();

            x.UsingRabbitMq((ctx, cfg) =>
            {
                cfg.Host(Host, _virtualHost, h =>
                {
                    h.Username(User);
                    h.Password(Pass);
                });

                // Bản sao của endpoint thật trong Program.cs, nhưng tên riêng + tự xóa.
                cfg.ReceiveEndpoint($"alert-measurement-{_suffix}", e =>
                {
                    e.AutoDelete = true;
                    e.Durable = false;

                    // Không tạo queue _error bền: nếu test lỗi thì không để lại rác trên broker.
                    e.DiscardFaultedMessages();
                    e.ConfigureConsumer<MeasurementRecordedConsumer>(ctx);
                });

                // Hai endpoint thu lại event mà Alert Service publish ra.
                cfg.ReceiveEndpoint($"alert-out-single-{_suffix}", e =>
                {
                    e.AutoDelete = true;
                    e.Durable = false;

                    // Không tạo queue _error bền: nếu test lỗi thì không để lại rác trên broker.
                    e.DiscardFaultedMessages();
                    e.ConfigureConsumer<AlertTriggeredCollector>(ctx);
                });

                cfg.ReceiveEndpoint($"alert-out-composite-{_suffix}", e =>
                {
                    e.AutoDelete = true;
                    e.Durable = false;

                    // Không tạo queue _error bền: nếu test lỗi thì không để lại rác trên broker.
                    e.DiscardFaultedMessages();
                    e.ConfigureConsumer<CompositeAlertTriggeredCollector>(ctx);
                });
            });
        });

        _provider = services.BuildServiceProvider(true);
        _bus = _provider.GetRequiredService<IBusControl>();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await _bus.StartAsync(cts.Token);
    }

    public async Task DisposeAsync()
    {
        if (_bus is not null)
        {
            await _bus.StopAsync();
        }

        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }

    /// <summary>
    /// aqi=162 + humidity=92 => đúng 1 AlertTriggered (aqi-unhealthy) và
    /// đúng 1 CompositeAlertTriggered (respiratory-risk), qua broker thật.
    /// </summary>
    [Fact]
    public async Task Publishes_single_and_composite_alerts_over_a_real_broker()
    {
        var region = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;

        await PublishAsync(region, EnviroMetrics.Aqi, 162, at);
        await PublishAsync(region, EnviroMetrics.Humidity, 92, at);

        var single = await _collected.WaitForSingleAsync(region, 1, Wait);
        var composite = await _collected.WaitForCompositeAsync(region, 1, Wait);

        var alert = Assert.Single(single);
        Assert.Equal(AlertRuleIds.For("aqi-unhealthy"), alert.RuleId);
        Assert.Equal(AlertSeverity.Warning, alert.Severity);
        Assert.Equal(EnviroMetrics.Aqi, alert.Metric);
        Assert.Equal(162, alert.Value);
        Assert.Equal(151, alert.Threshold);

        var comp = Assert.Single(composite);
        Assert.Equal(AlertRuleIds.For("respiratory-risk"), comp.RuleId);
        Assert.Equal(AlertSeverity.Warning, comp.Severity);
        Assert.StartsWith("Humid, polluted air", comp.Advice);

        Assert.Collection(
            comp.Conditions,
            c =>
            {
                Assert.Equal(EnviroMetrics.Aqi, c.Metric);
                Assert.Equal(162, c.Value);
                Assert.Equal(101, c.Threshold);
                Assert.Equal(">=", c.Comparator);
            },
            c =>
            {
                Assert.Equal(EnviroMetrics.Humidity, c.Metric);
                Assert.Equal(92, c.Value);
                Assert.Equal(85, c.Threshold);
                Assert.Equal(">=", c.Comparator);
            });
    }

    /// <summary>Gửi lại cùng điều kiện 6 lần qua broker vẫn chỉ sinh MỘT alert mỗi luật.</summary>
    [Fact]
    public async Task Repeating_the_same_condition_raises_only_one_alert()
    {
        var region = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;

        for (var i = 0; i < 6; i++)
        {
            await PublishAsync(region, EnviroMetrics.Aqi, 162, at.AddSeconds(i));
            await PublishAsync(region, EnviroMetrics.Humidity, 92, at.AddSeconds(i));
        }

        await _collected.WaitForSingleAsync(region, 1, Wait);
        await _collected.WaitForCompositeAsync(region, 1, Wait);

        // Chờ thêm để chắc chắn không có message thứ hai đang trên đường.
        await Task.Delay(TimeSpan.FromSeconds(3));

        Assert.Single(_collected.SingleFor(region));
        Assert.Single(_collected.CompositeFor(region));
        Assert.Equal(2, (await _alerts.GetActiveAsync(region)).Count);
    }

    /// <summary>Giá trị về bình thường => alert resolve, và KHÔNG có message mới nào.</summary>
    [Fact]
    public async Task Values_returning_to_normal_resolve_without_publishing_anything()
    {
        var region = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;

        await PublishAsync(region, EnviroMetrics.Aqi, 162, at);
        await PublishAsync(region, EnviroMetrics.Humidity, 92, at);

        await _collected.WaitForSingleAsync(region, 1, Wait);
        await _collected.WaitForCompositeAsync(region, 1, Wait);

        await PublishAsync(region, EnviroMetrics.Aqi, 40, at.AddMinutes(1));
        await PublishAsync(region, EnviroMetrics.Humidity, 50, at.AddMinutes(1));

        await WaitUntilAsync(
            async () => (await _alerts.GetActiveAsync(region)).Count == 0,
            Wait);

        Assert.Empty(await _alerts.GetActiveAsync(region));
        Assert.Single(_collected.SingleFor(region));
        Assert.Single(_collected.CompositeFor(region));
    }

    /// <summary>Alert đã resolve thì raise lại được, lần này có message thứ hai.</summary>
    [Fact]
    public async Task Alert_can_be_raised_again_after_it_resolved()
    {
        var region = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;

        await PublishAsync(region, EnviroMetrics.Aqi, 162, at);
        await _collected.WaitForSingleAsync(region, 1, Wait);

        await PublishAsync(region, EnviroMetrics.Aqi, 40, at.AddMinutes(1));
        await WaitUntilAsync(async () => (await _alerts.GetActiveAsync(region)).Count == 0, Wait);

        await PublishAsync(region, EnviroMetrics.Aqi, 170, at.AddMinutes(2));

        var single = await _collected.WaitForSingleAsync(region, 2, Wait);

        Assert.Equal(2, single.Count);
        Assert.All(single, a => Assert.Equal(AlertRuleIds.For("aqi-unhealthy"), a.RuleId));
    }

    /// <summary>
    /// Metric lạ không được làm consumer chết và không sinh alert.
    /// </summary>
    /// <remarks>
    /// Không test NaN ở đây: System.Text.Json mà MassTransit dùng từ chối serialize NaN/Infinity,
    /// nên giá trị như vậy không thể đi qua bus — bản thân transport đã là một lớp chặn.
    /// Việc consumer bỏ qua NaN vẫn được phủ bởi unit test
    /// <c>AlertProcessingServiceTests.Non_finite_value_is_ignored</c>.
    /// </remarks>
    [Fact]
    public async Task Unknown_metric_is_ignored_and_does_not_break_the_consumer()
    {
        var region = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;

        await PublishAsync(region, "khong-phai-metric", 9999, at);

        // Sau dữ liệu rác, một số đo hợp lệ vẫn phải chạy bình thường.
        await PublishAsync(region, EnviroMetrics.Noise, 93, at);

        var single = await _collected.WaitForSingleAsync(region, 1, Wait);

        Assert.Equal(AlertRuleIds.For("harmful-noise"), Assert.Single(single).RuleId);
    }

    private async Task PublishAsync(Guid region, string metric, double value, DateTimeOffset at) =>
        await _bus.Publish(new MeasurementRecorded(
            RegionId: region,
            Metric: metric,
            Value: value,
            Unit: MetricCatalog.Known.Contains(metric) ? MetricCatalog.UnitOf(metric) : string.Empty,
            Source: "integration-test",
            Timestamp: at));

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }

            await Task.Delay(100);
        }
    }

    // ---------------- thu message đầu ra ----------------

    public sealed class CollectedMessages
    {
        private readonly List<AlertTriggered> _single = [];
        private readonly List<CompositeAlertTriggered> _composite = [];
        private readonly Lock _gate = new();

        public void Add(AlertTriggered msg)
        {
            lock (_gate)
            {
                _single.Add(msg);
            }
        }

        public void Add(CompositeAlertTriggered msg)
        {
            lock (_gate)
            {
                _composite.Add(msg);
            }
        }

        public List<AlertTriggered> SingleFor(Guid region)
        {
            lock (_gate)
            {
                return _single.Where(m => m.RegionId == region).ToList();
            }
        }

        public List<CompositeAlertTriggered> CompositeFor(Guid region)
        {
            lock (_gate)
            {
                return _composite.Where(m => m.RegionId == region).ToList();
            }
        }

        public async Task<List<AlertTriggered>> WaitForSingleAsync(Guid region, int count, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                var found = SingleFor(region);

                if (found.Count >= count)
                {
                    return found;
                }

                await Task.Delay(100);
            }

            var last = SingleFor(region);
            Assert.Fail($"Chờ {timeout.TotalSeconds}s mà chỉ nhận {last.Count}/{count} AlertTriggered cho region {region}.");
            return last;
        }

        public async Task<List<CompositeAlertTriggered>> WaitForCompositeAsync(Guid region, int count, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                var found = CompositeFor(region);

                if (found.Count >= count)
                {
                    return found;
                }

                await Task.Delay(100);
            }

            var last = CompositeFor(region);
            Assert.Fail($"Chờ {timeout.TotalSeconds}s mà chỉ nhận {last.Count}/{count} CompositeAlertTriggered cho region {region}.");
            return last;
        }
    }

    public sealed class AlertTriggeredCollector : IConsumer<AlertTriggered>
    {
        private readonly CollectedMessages _collected;

        public AlertTriggeredCollector(CollectedMessages collected) => _collected = collected;

        public Task Consume(ConsumeContext<AlertTriggered> context)
        {
            _collected.Add(context.Message);
            return Task.CompletedTask;
        }
    }

    public sealed class CompositeAlertTriggeredCollector : IConsumer<CompositeAlertTriggered>
    {
        private readonly CollectedMessages _collected;

        public CompositeAlertTriggeredCollector(CollectedMessages collected) => _collected = collected;

        public Task Consume(ConsumeContext<CompositeAlertTriggered> context)
        {
            _collected.Add(context.Message);
            return Task.CompletedTask;
        }
    }
}
