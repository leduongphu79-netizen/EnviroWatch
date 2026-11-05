using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Yêu cầu h: không dòng log nào (kể cả Trace/Debug, kể cả message lỗi SMTP) chứa địa chỉ email đầy đủ.</summary>
public class LogLeakTests
{
    [Fact]
    public async Task No_log_line_contains_a_full_recipient_address_on_success_failure_rejection_and_sweep()
    {
        var capture = new CapturingLoggerProvider();
        using var loggers = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(capture));
        var host = new NotificationTestHost(loggers: loggers);

        // Thành công (Alice, Em), lỗi tạm thời có địa chỉ trong message, lỗi vĩnh viễn, rồi sweeper.
        host.Sender.FailWith = m => m.To switch
        {
            "alice@envirowatch.local" => new TransientEmailException("421 4.7.0 <alice@envirowatch.local> try later"),
            "em@envirowatch.local" => new PermanentEmailException("550 5.1.1 <em@envirowatch.local> unknown"),
            _ => null,
        };
        await host.HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));
        host.Sender.FailWith = _ => null;
        host.Time.Advance(TimeSpan.FromMinutes(10));
        await host.Sweeper.RunOnceAsync(default);
        await host.HandleAsync(TestData.Notice(TestData.CriticalAqiEvent()));

        Assert.NotEmpty(capture.Lines);
        Assert.Contains(capture.Lines, l => l.Contains("a***@envirowatch.local"));
        foreach (var address in TestData.All.Select(s => s.Email))
        {
            Assert.DoesNotContain(capture.Lines, l => l.Contains(address, StringComparison.OrdinalIgnoreCase));
        }

        // detail lưu DB cũng đã che.
        var details = host.Memory.Deliveries.Select(d => d.Detail).OfType<string>().ToList();
        Assert.NotEmpty(details);
        foreach (var address in TestData.All.Select(s => s.Email))
        {
            Assert.DoesNotContain(details, d => d.Contains(address, StringComparison.OrdinalIgnoreCase));
        }
    }
}
