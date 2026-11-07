namespace EnviroWatch.Environmental.Api.Domain;

/// <param name="Inserted">false = đã có dòng cùng khóa (region, metric, recorded_at); dòng cũ được giữ.</param>
/// <param name="ExistingValue">Giá trị của dòng đã có khi <paramref name="Inserted"/> = false.</param>
public sealed record InsertResult(bool Inserted, double? ExistingValue)
{
    public static InsertResult New { get; } = new(true, null);

    public static InsertResult Duplicate(double existing) => new(false, existing);
}
