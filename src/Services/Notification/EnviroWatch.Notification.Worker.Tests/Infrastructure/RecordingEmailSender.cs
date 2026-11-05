using System.Collections.Concurrent;
using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>
/// SMTP giả: ghi lại mọi mail "đã gửi"; có thể lập trình để lỗi theo từng mail (<see cref="FailWith"/>)
/// và chậm lại (<see cref="Delay"/>, dùng cho test tranh chấp).
/// </summary>
public sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<OutgoingEmail> _sent = new();
    private int _attempts;

    /// <summary>Trả về exception để giả lập lỗi cho mail đó; null = gửi thành công.</summary>
    public Func<OutgoingEmail, Exception?> FailWith { get; set; } = _ => null;

    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    public IReadOnlyList<OutgoingEmail> Sent => _sent.ToArray();

    public int Attempts => Volatile.Read(ref _attempts);

    public IReadOnlyList<OutgoingEmail> SentTo(string email) => Sent.Where(m => m.To == email).ToList();

    public async Task SendAsync(OutgoingEmail email, CancellationToken ct)
    {
        Interlocked.Increment(ref _attempts);

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, ct);
        }

        var failure = FailWith(email);
        if (failure is not null)
        {
            throw failure;
        }

        _sent.Enqueue(email);
    }

    /// <summary>Lỗi tạm thời đúng <paramref name="times"/> lần đầu cho địa chỉ đó, sau đó thành công.</summary>
    public void FailTransiently(string email, int times)
    {
        var remaining = times;
        FailWith = m => m.To == email && Interlocked.Decrement(ref remaining) >= 0
            ? new TransientEmailException("SMTP connection refused (simulated)")
            : null;
    }
}
