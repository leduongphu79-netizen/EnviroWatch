namespace EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

/// <param name="Plan"><c>null</c> = bỏ cả snapshot (lý do ở <paramref name="RejectReason"/>).</param>
/// <param name="Dropped">Mục bị bỏ riêng lẻ; mô tả đã làm sạch, không có email.</param>
public sealed record SnapshotValidation(SubscriptionSyncPlan? Plan, string? RejectReason, IReadOnlyList<string> Dropped);
