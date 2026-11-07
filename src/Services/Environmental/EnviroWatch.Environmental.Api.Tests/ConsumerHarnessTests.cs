using EnviroWatch.Contracts.Events;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Messaging;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// Consumer qua MassTransit test harness (in-memory, KHÔNG RabbitMQ thật) với đúng cấu hình endpoint của production
/// (<see cref="EnvironmentalEndpoint.Configure"/>), chỉ rút retry về 0 giây.
/// </summary>
public sealed class ConsumerHarnessTests : IAsyncLifetime
{
    private readonly InMemoryReadingStore _store = new();
    private ServiceProvider _provider = null!;
    private ITestHarness _harness = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new ManualTimeProvider(TestData.Now))
            .AddSingleton(Options.Create(new EnvironmentalOptions()))
            .AddSingleton<IReadingStore>(_store)
            .AddScoped<MeasurementRecorder>();

        services.AddMassTransitTestHarness(x =>
        {
            x.AddConsumer<MeasurementRecordedConsumer>();
            x.UsingInMemory((ctx, cfg) =>
                cfg.ReceiveEndpoint(EnvironmentalEndpoint.QueueName, e =>
                    EnvironmentalEndpoint.Configure(e, ctx, [TimeSpan.Zero])));
        });

        _provider = services.BuildServiceProvider(validateScopes: true);
        _harness = _provider.GetRequiredService<ITestHarness>();
        await _harness.Start();
    }

    public async Task DisposeAsync()
    {
        await _harness.Stop();
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task Same_message_published_three_times_is_consumed_three_times_but_stored_once()
    {
        var msg = TestData.Msg();
        for (var i = 0; i < 3; i++)
        {
            await _harness.Bus.Publish(msg); // mỗi lần một MessageId mới — giống publish lại thủ công
        }

        await ConsumedAsync(3);
        Assert.Single(_store.Rows);
        Assert.False(await _harness.Published.Any<Fault<MeasurementRecorded>>());
    }

    [Fact]
    public async Task Junk_messages_do_not_fault_and_do_not_block_the_valid_one()
    {
        await _harness.Bus.Publish(TestData.Msg(metric: "radon"));
        await _harness.Bus.Publish(TestData.Msg() with { RegionId = Guid.NewGuid() });
        await _harness.Bus.Publish(TestData.Msg(at: TestData.Now.AddHours(1)));
        await _harness.Bus.Publish(TestData.Msg(source: "evil\r\nsource"));
        await _harness.Bus.Publish(TestData.Msg(metric: "pm25", value: 41.2));

        await ConsumedAsync(5);
        var row = Assert.Single(_store.Rows);
        Assert.Equal("pm25", row.Metric);
        Assert.False(await _harness.Published.Any<Fault<MeasurementRecorded>>());
    }

    [Fact]
    public async Task Out_of_order_messages_are_all_stored()
    {
        await _harness.Bus.Publish(TestData.Msg(value: 40, at: TestData.Now));
        await _harness.Bus.Publish(TestData.Msg(value: 162, at: TestData.Now.AddMinutes(-15)));

        await ConsumedAsync(2);
        Assert.Equal(2, _store.Rows.Count);
    }

    private async Task ConsumedAsync(int count)
    {
        var consumer = _harness.GetConsumerHarness<MeasurementRecordedConsumer>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (consumer.Consumed.Select<MeasurementRecorded>().Count() < count && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.Equal(count, consumer.Consumed.Select<MeasurementRecorded>().Count());
        await _harness.InactivityTask; // chờ xử lý xong hẳn (kể cả ghi store) trước khi assert
    }
}
