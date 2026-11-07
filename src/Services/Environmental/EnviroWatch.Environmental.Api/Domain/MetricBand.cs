namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Một dải phân loại: mọi giá trị <c>&lt;= UpTo</c> (cận trên BAO GỒM, như <c>metrics.js</c>).</summary>
/// <param name="UpTo"><c>null</c> = vô cực. Dùng null thay cho <c>double.PositiveInfinity</c> vì JSON không biểu diễn được Infinity.</param>
/// <param name="Label">Nhãn hiển thị (tiếng Anh, giống prototype).</param>
/// <param name="Level">0 (tốt nhất) .. 5 (xấu nhất) — quyết định màu.</param>
public sealed record MetricBand(double? UpTo, string Label, int Level);
