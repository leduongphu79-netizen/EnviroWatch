namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Kết quả gửi một lô delivery đã claim. <see cref="Failed"/> = lỗi tạm thời còn thử lại được.</summary>
public sealed record DispatchResult(int Sent, int Failed, int Rejected, int Abandoned)
{
    public static readonly DispatchResult Empty = new(0, 0, 0, 0);
}
