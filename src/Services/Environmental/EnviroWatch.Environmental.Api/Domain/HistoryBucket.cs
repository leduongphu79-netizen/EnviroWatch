namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Một bucket đã gộp. <see cref="Start"/> là đầu bucket, căn theo nửa đêm UTC.</summary>
public sealed record HistoryBucket(DateTimeOffset Start, double Avg, double Min, double Max, int Count);
