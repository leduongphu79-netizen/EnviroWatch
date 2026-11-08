using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Domain.SubscriptionSync;

/// <param name="Published">Số snapshot đã phát và đánh dấu trong lượt này.</param>
/// <param name="FailureType">Tên kiểu lỗi khi publish thất bại (chỉ tên: message có thể nêu host broker); <c>null</c> nếu lượt thành công.</param>
public sealed record PublishRunResult(int Published, string? FailureType)
{
    public bool Failed => FailureType is not null;
}

/// <summary>Một lượt của publisher (design §2.1). Không biết gì về RabbitMQ hay vòng lặp nền.</summary>
public sealed class SnapshotPublishRunner
{
    private readonly ISnapshotOutbox _outbox;
    private readonly ISnapshotPublisher _publisher;
    private readonly SubscriptionSyncOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<SnapshotPublishRunner> _log;

    public SnapshotPublishRunner(
        ISnapshotOutbox outbox, ISnapshotPublisher publisher, IOptions<IdentityServiceOptions> options,
        TimeProvider time, ILogger<SnapshotPublishRunner> log)
    {
        _outbox = outbox;
        _publisher = publisher;
        _options = options.Value.SubscriptionSync;
        _time = time;
        _log = log;
    }

    public async Task<PublishRunResult> RunOnceAsync(CancellationToken ct)
    {
        var pending = await _outbox.ReadPendingAsync(_options.BatchSize, ct);
        var published = 0;

        foreach (var user in pending)
        {
            var snapshot = SnapshotFactory.From(user, _time.GetUtcNow());

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_options.PublishTimeout);

            try
            {
                await _publisher.PublishAsync(snapshot, timeout.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Lỗi broker là lỗi chung của cả lượt: thử tiếp người sau chỉ tốn thêm một lần timeout. Chưa đánh dấu nên lượt sau gửi lại.
                return new PublishRunResult(published, ex.GetType().Name);
            }

            // Chỉ đánh dấu SAU khi publish thành công; đảo lại thì lỗi publish làm mất thay đổi vĩnh viễn.
            await _outbox.MarkPublishedAsync(user.UserId, user.Version, ct);
            published++;

            // Chỉ định danh + số lượng: không email, không in cả object snapshot (design §6).
            _log.LogDebug(
                "Published subscription snapshot for user {UserId} version {Version} with {Count} entries",
                user.UserId, user.Version, snapshot.Subscriptions.Count);
        }

        return new PublishRunResult(published, null);
    }
}

/// <summary>Thời gian chờ sau một lượt: lỗi liên tiếp thì 1 s, gấp đôi, tới trần; thành công thì về chu kỳ thường.</summary>
public static class PublishBackoff
{
    public static TimeSpan Next(int consecutiveFailures, TimeSpan pollInterval, TimeSpan maxBackoff)
    {
        if (consecutiveFailures <= 0)
        {
            return pollInterval;
        }

        // Giới hạn số mũ trước khi tính: 2^n tràn số với chuỗi lỗi dài (RabbitMQ sập vài ngày).
        var seconds = Math.Pow(2, Math.Min(consecutiveFailures - 1, 30));
        return TimeSpan.FromSeconds(Math.Min(seconds, maxBackoff.TotalSeconds));
    }
}
