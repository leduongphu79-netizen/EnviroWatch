namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Thay đổi trạng thái sau một lần đánh giá: cái nào mới raise, cái nào vừa resolve.
/// Alert đang kéo dài KHÔNG xuất hiện ở đây (đó chính là cơ chế chống báo trùng).
/// </summary>
public sealed record AlertStateChange(
    IReadOnlyList<RaisedAlert> Raised,
    IReadOnlyList<ResolvedAlert> Resolved)
{
    public static readonly AlertStateChange Empty = new([], []);

    public bool IsEmpty => Raised.Count == 0 && Resolved.Count == 0;
}
