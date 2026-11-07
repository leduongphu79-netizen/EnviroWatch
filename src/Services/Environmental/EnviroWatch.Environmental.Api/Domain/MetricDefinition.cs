namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Thông tin hiển thị + dải phân loại của một metric.</summary>
/// <param name="Standard">Nguồn của dải — xem <see cref="MetricStandards"/>.</param>
/// <param name="Note">Ghi chú nghiệp vụ trả ra cho client, null nếu không có.</param>
public sealed record MetricDefinition(
    string Metric,
    string Label,
    string Short,
    string Unit,
    string Group,
    int Decimals,
    string Standard,
    IReadOnlyList<MetricBand> Bands,
    string? Note = null)
{
    /// <summary>Dải tự đặt, chưa đối chiếu chuẩn — phải rà soát trước khi nộp (design §5.2).</summary>
    public bool Illustrative => Standard == MetricStandards.Illustrative;
}
