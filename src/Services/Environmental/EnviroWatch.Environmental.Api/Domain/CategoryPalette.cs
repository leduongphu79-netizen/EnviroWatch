namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// Màu theo level, chép từ biến CSS <c>--l0..--l5</c> của <c>prototype/public/index.html</c> (design §13, câu 13),
/// để Vue kế thừa đúng giao diện prototype. Không phải màu chính thức EPA.
/// </summary>
public static class CategoryPalette
{
    public const string NoData = "#9e9e9e";

    private static readonly string[] ByLevel = ["#2e7d32", "#b78900", "#e65100", "#c62828", "#6a1b9a", "#4e342e"];

    public static IReadOnlyList<string> Levels => ByLevel;

    /// <summary>Level ngoài 0..5 bị kẹp giống <c>Math.min(5, l)</c> của prototype.</summary>
    public static string ForLevel(int level) => ByLevel[Math.Clamp(level, 0, ByLevel.Length - 1)];
}
