namespace EnviroWatch.Notification.Worker.Domain.InMemory;

/// <summary>
/// <see cref="INotificationStore"/> trong bộ nhớ cho unit test (Bước 2). Cùng ngữ nghĩa với
/// <c>PostgresNotificationStore</c>: khóa duy nhất (RuleId, RegionId, Since, UserId), claim nguyên tử
/// dưới một lock, giới hạn MaxAttempts / MaxAge / Lease giống hệt câu SQL.
/// </summary>
public sealed class InMemoryNotificationStore : INotificationStore
{
    private readonly object _gate = new();
    private readonly List<NotificationRow> _notifications = new();
    private readonly List<DeliveryRow> _deliveries = new();

    public IReadOnlyList<NotificationRow> Notifications
    {
        get { lock (_gate) { return _notifications.Select(n => n with { }).ToList(); } }
    }

    public IReadOnlyList<DeliveryRow> Deliveries
    {
        get { lock (_gate) { return _deliveries.Select(d => d.Clone()).ToList(); } }
    }

    /// <summary>Chỉ dùng trong test: sửa trực tiếp một delivery (ví dụ giả lập thời gian trôi).</summary>
    public void Mutate(Guid deliveryId, Action<DeliveryRow> change)
    {
        lock (_gate)
        {
            change(_deliveries.Single(d => d.Id == deliveryId));
        }
    }

    public Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetLastEmailSentAsync(
        IReadOnlyCollection<Guid> subscriptionIds, Guid ruleId, Guid regionId, DateTimeOffset sentAfter, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyDictionary<Guid, DateTimeOffset> result = _deliveries
                .Where(d => d.Status == DeliveryStatus.Sent && d.SentAt >= sentAfter
                    && subscriptionIds.Contains(d.SubscriptionId)
                    && d.Key.RuleId == ruleId && d.Key.RegionId == regionId)
                .GroupBy(d => d.SubscriptionId)
                .ToDictionary(g => g.Key, g => g.Max(d => d.SentAt!.Value));
            return Task.FromResult(result);
        }
    }

    public Task<int> InsertPlannedAsync(
        AlertNotice notice, IReadOnlyList<PlannedNotification> items, Guid? sourceMessageId, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var inserted = 0;
            foreach (var p in items)
            {
                if (_notifications.Any(n => n.Key == notice.Key && n.UserId == p.Subscription.UserId))
                {
                    continue; // ON CONFLICT DO NOTHING
                }

                _notifications.Add(new NotificationRow(
                    p.NotificationId, p.Subscription.UserId, p.Subscription.Id, notice.Key, notice.KindValue,
                    notice.Severity, p.Title, p.Body, NoticePayload.ToJson(notice), sourceMessageId, now, null));

                _deliveries.Add(new DeliveryRow
                {
                    Id = p.DeliveryId,
                    NotificationId = p.NotificationId,
                    SubscriptionId = p.Subscription.Id,
                    Key = notice.Key,
                    Recipient = p.Subscription.Email,
                    RecipientName = p.Subscription.DisplayName,
                    Subject = p.Email.Subject,
                    BodyText = p.Email.TextBody,
                    BodyHtml = p.Email.HtmlBody,
                    AlertTag = notice.Tag,
                    Status = p.DeliveryStatus,
                    Detail = p.Detail,
                    CreatedAt = now,
                });
                inserted++;
            }

            return Task.FromResult(inserted);
        }
    }

    public Task<IReadOnlyList<ClaimedDelivery>> ClaimForAlertAsync(AlertKey key, ClaimPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(Claim(_deliveries.Where(d => d.Key == key && IsClaimable(d, policy, now)), now));
        }
    }

    public Task<IReadOnlyList<ClaimedDelivery>> ClaimDueForRetryAsync(
        ClaimPolicy policy, TimeSpan minIdle, int batchSize, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var due = _deliveries
                .Where(d => IsClaimable(d, policy, now)
                    && (d.Status == DeliveryStatus.Sending || (d.LastAttemptAt ?? d.CreatedAt) <= now - minIdle))
                .OrderBy(d => d.CreatedAt)
                .Take(batchSize);
            return Task.FromResult(Claim(due, now));
        }
    }

    public Task MarkSentAsync(Guid deliveryId, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var d = _deliveries.Single(x => x.Id == deliveryId);
            if (d.Status == DeliveryStatus.Sending)
            {
                d.Status = DeliveryStatus.Sent;
                d.SentAt = now;
                d.ClaimedAt = null;
                d.Detail = null;
            }

            return Task.CompletedTask;
        }
    }

    public Task<string> MarkFailedAsync(Guid deliveryId, string detail, int maxAttempts, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var d = _deliveries.Single(x => x.Id == deliveryId);
            if (d.Status == DeliveryStatus.Sending)
            {
                d.Status = d.Attempts >= maxAttempts ? DeliveryStatus.Abandoned : DeliveryStatus.Failed;
                d.Detail = detail;
                d.ClaimedAt = null;
            }

            return Task.FromResult(d.Status);
        }
    }

    public Task MarkRejectedAsync(Guid deliveryId, string detail, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var d = _deliveries.Single(x => x.Id == deliveryId);
            if (d.Status == DeliveryStatus.Sending)
            {
                d.Status = DeliveryStatus.Rejected;
                d.Detail = detail;
                d.ClaimedAt = null;
            }

            return Task.CompletedTask;
        }
    }

    public Task<int> AbandonExhaustedAsync(ClaimPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var count = 0;
            foreach (var d in _deliveries)
            {
                var open = d.Status is DeliveryStatus.Pending or DeliveryStatus.Failed
                    || (d.Status == DeliveryStatus.Sending && d.ClaimedAt < now - policy.Lease);
                if (open && (d.Attempts >= policy.MaxAttempts || d.CreatedAt <= now - policy.MaxAge))
                {
                    d.Status = DeliveryStatus.Abandoned;
                    d.Detail = AbandonDetail(d.Detail, d.Attempts >= policy.MaxAttempts);
                    d.ClaimedAt = null;
                    count++;
                }
            }

            return Task.FromResult(count);
        }
    }

    public Task<IReadOnlyList<DeliverySummary>> GetDeliveriesForAlertAsync(AlertKey key, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<DeliverySummary> result = _deliveries
                .Where(d => d.Key == key)
                .Select(d => new DeliverySummary(d.Id, d.NotificationId, d.SubscriptionId, d.Status, d.Attempts, d.Detail))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public static string AbandonDetail(string? previous, bool exhausted)
    {
        var reason = exhausted ? "abandoned: max attempts reached" : "abandoned: alert older than MaxAge";
        return string.IsNullOrEmpty(previous) ? reason : $"{reason}; last error: {previous}";
    }

    private static bool IsClaimable(DeliveryRow d, ClaimPolicy policy, DateTimeOffset now) =>
        d.Attempts < policy.MaxAttempts
        && d.CreatedAt > now - policy.MaxAge
        && (d.Status is DeliveryStatus.Pending or DeliveryStatus.Failed
            || (d.Status == DeliveryStatus.Sending && d.ClaimedAt < now - policy.Lease));

    private static IReadOnlyList<ClaimedDelivery> Claim(IEnumerable<DeliveryRow> rows, DateTimeOffset now)
    {
        var claimed = new List<ClaimedDelivery>();
        foreach (var d in rows.ToList())
        {
            d.Status = DeliveryStatus.Sending;
            d.Attempts++;
            d.ClaimedAt = now;
            d.LastAttemptAt = now;
            claimed.Add(new ClaimedDelivery(
                d.Id, d.NotificationId, d.SubscriptionId, d.Recipient, d.RecipientName,
                d.Subject, d.BodyText, d.BodyHtml, d.AlertTag, d.Attempts));
        }

        return claimed;
    }

    public sealed record NotificationRow(
        Guid Id,
        Guid UserId,
        Guid SubscriptionId,
        AlertKey Key,
        string Kind,
        string Severity,
        string Title,
        string Body,
        string Payload,
        Guid? SourceMessageId,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ReadAt);

    public sealed class DeliveryRow
    {
        public Guid Id { get; set; }
        public Guid NotificationId { get; set; }
        public Guid SubscriptionId { get; set; }
        public AlertKey Key { get; set; } = null!;
        public string Recipient { get; set; } = string.Empty;
        public string RecipientName { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string BodyText { get; set; } = string.Empty;
        public string BodyHtml { get; set; } = string.Empty;
        public string AlertTag { get; set; } = string.Empty;
        public string Status { get; set; } = DeliveryStatus.Pending;
        public int Attempts { get; set; }
        public string? Detail { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? LastAttemptAt { get; set; }
        public DateTimeOffset? ClaimedAt { get; set; }
        public DateTimeOffset? SentAt { get; set; }

        public DeliveryRow Clone() => (DeliveryRow)MemberwiseClone();
    }
}
