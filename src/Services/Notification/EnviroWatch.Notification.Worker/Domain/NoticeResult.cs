namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Kết quả của <see cref="AlertNoticeFactory"/>: notice hợp lệ, hoặc lý do từ chối (đã làm sạch để log).</summary>
public sealed record NoticeResult(AlertNotice? Notice, string? RejectReason)
{
    public bool IsValid => Notice is not null;

    public static NoticeResult Reject(string reason) => new(null, reason);
}
