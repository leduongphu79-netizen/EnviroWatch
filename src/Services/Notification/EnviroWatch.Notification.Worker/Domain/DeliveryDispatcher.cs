using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Gửi các delivery ĐÃ CLAIM, cô lập lỗi từng người nhận (docs §6.2). Dùng chung cho consumer và sweeper.
/// </summary>
public sealed class DeliveryDispatcher
{
    private readonly INotificationStore _store;
    private readonly IEmailSender _sender;
    private readonly TimeProvider _time;
    private readonly NotificationOptions _options;
    private readonly ILogger<DeliveryDispatcher> _log;

    public DeliveryDispatcher(
        INotificationStore store,
        IEmailSender sender,
        TimeProvider time,
        IOptions<NotificationOptions> options,
        ILogger<DeliveryDispatcher> log)
    {
        _store = store;
        _sender = sender;
        _time = time;
        _options = options.Value;
        _log = log;
    }

    public async Task<DispatchResult> DispatchAsync(IReadOnlyList<ClaimedDelivery> claimed, CancellationToken ct)
    {
        int sent = 0, failed = 0, rejected = 0, abandoned = 0;

        foreach (var d in claimed)
        {
            var email = new OutgoingEmail(d.Id, d.Recipient, d.RecipientName, d.Subject, d.BodyText, d.BodyHtml, d.AlertTag);

            try
            {
                await _sender.SendAsync(email, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Host đang dừng: delivery giữ 'sending' và sẽ được claim lại sau ClaimLease.
                throw;
            }
            catch (PermanentEmailException ex)
            {
                var detail = Describe(ex);
                await _store.MarkRejectedAsync(d.Id, detail, _time.GetUtcNow(), ct);
                rejected++;
                _log.LogWarning(
                    "Email to {Recipient} (subscription {SubscriptionId}) rejected permanently, will not retry: {Detail}",
                    EmailMask.Mask(d.Recipient), d.SubscriptionId, detail);
                continue;
            }
            catch (Exception ex)
            {
                var detail = Describe(ex);
                var status = await _store.MarkFailedAsync(d.Id, detail, _options.Delivery.MaxAttempts, _time.GetUtcNow(), ct);
                if (status == DeliveryStatus.Abandoned)
                {
                    abandoned++;
                }
                else
                {
                    failed++;
                }

                _log.LogWarning(
                    "Email to {Recipient} (subscription {SubscriptionId}) failed on attempt {Attempt}/{MaxAttempts} -> {Status}: {Detail}",
                    EmailMask.Mask(d.Recipient), d.SubscriptionId, d.Attempts, _options.Delivery.MaxAttempts, status, detail);
                continue;
            }

            await _store.MarkSentAsync(d.Id, _time.GetUtcNow(), ct);
            sent++;
            _log.LogDebug(
                "Email sent to {Recipient} (subscription {SubscriptionId}, delivery {DeliveryId}, attempt {Attempt})",
                EmailMask.Mask(d.Recipient), d.SubscriptionId, d.Id, d.Attempts);
        }

        return new DispatchResult(sent, failed, rejected, abandoned);
    }

    /// <summary>Mô tả lỗi để log / lưu DB: tên kiểu + message đã che email, tối đa 500 ký tự.</summary>
    public static string Describe(Exception ex)
    {
        var root = ex is TransientEmailException or PermanentEmailException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
        return TextSanitizer.Clean(EmailMask.Redact(root), 500);
    }
}
