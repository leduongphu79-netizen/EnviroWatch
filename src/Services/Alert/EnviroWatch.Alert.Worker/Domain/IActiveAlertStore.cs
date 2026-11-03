namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Nơi lưu các alert đang kéo dài — trừu tượng hóa <c>AlertTracker.active</c> của prototype.
/// Bước 2 dùng <see cref="InMemory.InMemoryActiveAlertStore"/>; Bước 3 thêm bản EF Core trên
/// <c>alert_db</c> với ràng buộc UNIQUE(region_id, rule_code).
/// </summary>
public interface IActiveAlertStore
{
    Task<IReadOnlyList<ActiveAlert>> GetActiveAsync(Guid regionId, CancellationToken ct = default);

    /// <summary>Thêm alert mới. Trả về <c>false</c> nếu đã có alert cùng (region, rule) — coi như đang active.</summary>
    Task<bool> TryAddAsync(ActiveAlert alert, CancellationToken ct = default);

    /// <summary>Lưu lại giá trị thực tế mới của một alert đang active, không phát event.</summary>
    Task RefreshAsync(ActiveAlert alert, CancellationToken ct = default);

    Task RemoveAsync(Guid regionId, string ruleCode, CancellationToken ct = default);
}
