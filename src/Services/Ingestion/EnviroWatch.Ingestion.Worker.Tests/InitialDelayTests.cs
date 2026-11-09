using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Hosting;
using EnviroWatch.Ingestion.Worker.Messaging;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>Ingestion:InitialDelay: chờ trước chu kỳ đầu, hủy được khi host dừng, không đổi hành vi khi bằng 0.</summary>
public class InitialDelayTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Poll = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Thirty = TimeSpan.FromSeconds(30);

    private sealed class CountingSink : IMeasurementSink
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task PublishAsync(Region region, IReadOnlyList<RawMeasurement> measurements, DateTimeOffset at, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.CompletedTask;
        }
    }

    private static (IngestionWorker Worker, CountingSink Sink, ManualTimeProvider Time) Build(TimeSpan initialDelay)
    {
        var time = new ManualTimeProvider(Start);
        var sink = new CountingSink();
        var adapter = new SimulatedAdapter();
        var poller = new RegionPoller([adapter], fallbackEnabled: false, scenario: null);
        var cycle = new IngestionCycle(poller, sink, [RegionCatalog.All[0]], maxConcurrency: 1, time, NullLogger<IngestionCycle>.Instance);
        var worker = new IngestionWorker(
            cycle,
            Options.Create(new IngestionOptions { PollInterval = Poll, InitialDelay = initialDelay }),
            time,
            new AdapterSet([adapter]),
            NullLogger<IngestionWorker>.Instance);
        return (worker, sink, time);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "condition not reached in 10 s");
            await Task.Delay(5);
        }
    }

    /// <summary>Thời gian thực để luồng nền có cơ hội chạy trước khi kết luận "chưa có gì xảy ra".</summary>
    private static Task Settle() => Task.Delay(150);

    private static async Task StopAsync(IngestionWorker worker)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await worker.StopAsync(timeout.Token);
    }

    [Fact]
    public void Default_is_zero()
    {
        Assert.Equal(TimeSpan.Zero, new IngestionOptions().InitialDelay);
    }

    [Fact]
    public async Task Zero_runs_the_first_cycle_without_the_clock_moving()
    {
        var (worker, sink, _) = Build(TimeSpan.Zero);

        await worker.StartAsync(CancellationToken.None);
        await Eventually(() => sink.Calls == 1);

        await StopAsync(worker);
    }

    [Fact]
    public async Task Waits_exactly_the_configured_delay()
    {
        var (worker, sink, time) = Build(Thirty);
        await worker.StartAsync(CancellationToken.None);
        await Eventually(() => time.ArmedTimers == 1);

        time.Advance(Thirty - TimeSpan.FromMilliseconds(1));
        await Settle();
        Assert.Equal(0, sink.Calls);

        time.Advance(TimeSpan.FromMilliseconds(1));
        await Eventually(() => sink.Calls == 1);

        await StopAsync(worker);
    }

    [Fact]
    public async Task Only_the_first_cycle_waits_and_the_next_comes_one_poll_interval_later()
    {
        var (worker, sink, time) = Build(Thirty);
        await worker.StartAsync(CancellationToken.None);
        await Eventually(() => time.ArmedTimers == 1);
        time.Advance(Thirty);
        await Eventually(() => sink.Calls == 1);
        await Eventually(() => time.ArmedTimers == 1);

        time.Advance(Poll - TimeSpan.FromSeconds(1));
        await Settle();
        Assert.Equal(1, sink.Calls);

        time.Advance(TimeSpan.FromSeconds(1));
        await Eventually(() => sink.Calls == 2);

        time.Advance(Poll);
        await Eventually(() => sink.Calls == 3);

        await StopAsync(worker);
    }

    [Fact]
    public async Task Stopping_during_the_delay_publishes_nothing_and_ends_at_once()
    {
        var (worker, sink, time) = Build(Thirty);
        await worker.StartAsync(CancellationToken.None);
        await Eventually(() => time.ArmedTimers == 1);
        time.Advance(TimeSpan.FromSeconds(10));

        await StopAsync(worker);

        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully, "the worker must end when the host stops");
        time.Advance(TimeSpan.FromMinutes(5));
        await Settle();
        Assert.Equal(0, sink.Calls);
    }

    [Theory]
    [InlineData("00:00:00", true)]
    [InlineData("00:00:30", true)]
    [InlineData("01:00:00", true)]
    [InlineData("01:00:00.001", false)]
    [InlineData("-00:00:00.001", false)]
    [InlineData("-00:05:00", false)]
    public void Validator_accepts_only_zero_to_one_hour(string value, bool valid)
    {
        var errors = IngestionOptionsValidator.Check(new IngestionOptions { InitialDelay = TimeSpan.Parse(value) });

        Assert.Equal(valid, !errors.Any(e => e.Contains("InitialDelay")));
    }

    private static IHost HostWith(string initialDelay)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Ingestion:InitialDelay"] = initialDelay });
        builder.Services.AddIngestionCore(builder.Configuration);
        return builder.Build();
    }

    [Theory]
    [InlineData("-00:00:05")]
    [InlineData("02:00:00")]
    [InlineData("rubbish")]
    public async Task A_bad_value_stops_the_host_from_starting(string value)
    {
        using var host = HostWith(value);

        await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync());
    }

    [Fact]
    public async Task A_good_value_lets_the_host_start()
    {
        using var host = HostWith("00:00:30");

        await host.StartAsync();
        await host.StopAsync();
    }

    [Fact]
    public async Task Smoke_does_not_wait_for_the_initial_delay()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ingestion:InitialDelay"] = "01:00:00" }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new ManualTimeProvider(Start)); // đồng hồ không bao giờ chạy: nếu smoke chờ thì sẽ treo
        services.AddIngestionCore(config);
        await using var provider = services.BuildServiceProvider();
        var output = new StringWriter();

        await SmokeRunner.RunAsync(provider, "hanoi", output, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("== SMOKE hanoi", output.ToString());
    }
}
