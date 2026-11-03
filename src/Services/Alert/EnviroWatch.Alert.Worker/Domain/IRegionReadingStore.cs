namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Giữ giá trị mới nhất của từng metric theo region, để dựng lại snapshot mà prototype có sẵn.
/// </summary>
public interface IRegionReadingStore
{
    /// <summary>
    /// Ghi nhận một số đo rồi trả về snapshot các metric còn trong hạn
    /// <see cref="AlertOptions.ReadingTtl"/> tính theo <paramref name="recordedAt"/>.
    /// </summary>
    Task<MetricSnapshot> ApplyAsync(
        Guid regionId,
        string metric,
        double value,
        DateTimeOffset recordedAt,
        CancellationToken ct = default);
}
