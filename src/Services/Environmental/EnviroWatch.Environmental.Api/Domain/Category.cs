namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Kết quả phân loại trả cho client.</summary>
/// <param name="Level">null chỉ với <see cref="NoData"/>.</param>
public sealed record Category(string Label, int? Level, string Color)
{
    public static Category NoData { get; } = new("No data", null, CategoryPalette.NoData);
}
