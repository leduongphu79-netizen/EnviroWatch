namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Lưu trữ time-series. Bản Postgres ở <c>Data/</c>, bản in-memory ở <c>Domain/InMemory/</c> — cùng ngữ nghĩa.</summary>
public interface IReadingStore
{
    /// <summary>Ghi idempotent: trùng khóa thì giữ bản đầu tiên (design §2.2, câu 5).</summary>
    Task<InsertResult> InsertAsync(Measurement measurement, CancellationToken ct = default);

    /// <summary>
    /// Dòng mới nhất cho mỗi cặp (vùng, metric) có dữ liệu. Cặp chưa có dữ liệu thì không có trong kết quả.
    /// </summary>
    Task<IReadOnlyList<LatestReading>> GetLatestAsync(
        IReadOnlyList<Guid> regionIds,
        IReadOnlyList<string> metrics,
        CancellationToken ct = default);

    /// <summary>
    /// Gộp <c>[from, to]</c> (hai đầu bao gồm) thành bucket rộng <paramref name="width"/>, căn theo
    /// <see cref="BucketPlanner.Origin"/>, sắp tăng dần. Bucket rỗng không có trong kết quả.
    /// </summary>
    Task<IReadOnlyList<HistoryBucket>> GetBucketsAsync(
        Guid regionId,
        string metric,
        DateTimeOffset from,
        DateTimeOffset to,
        TimeSpan width,
        CancellationToken ct = default);
}
