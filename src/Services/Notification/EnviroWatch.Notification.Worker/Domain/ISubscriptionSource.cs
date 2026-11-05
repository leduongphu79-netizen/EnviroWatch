namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Nguồn đọc đăng ký. Consumer chỉ biết interface này, nên đổi bên GHI (seed → Identity) không
/// phải sửa luồng xử lý cảnh báo.
/// </summary>
public interface ISubscriptionSource
{
    Task<IReadOnlyList<Subscription>> GetEnabledForRegionAsync(Guid regionId, CancellationToken ct);
}
