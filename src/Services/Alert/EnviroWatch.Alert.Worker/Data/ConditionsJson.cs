using System.Text.Json;
using System.Text.Json.Serialization;
using EnviroWatch.Alert.Worker.Domain;

namespace EnviroWatch.Alert.Worker.Data;

/// <summary>
/// Serialize danh sách điều kiện vào cột <c>conditions jsonb</c> và đọc ngược lại.
/// Lưu <c>op</c> dưới dạng ký hiệu (<c>"&gt;="</c>) để người đọc DB hiểu được ngay,
/// không phụ thuộc thứ tự enum.
/// </summary>
public static class ConditionsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string Serialize(IReadOnlyList<EvaluatedCondition> conditions)
    {
        var rows = new List<Row>(conditions.Count);

        foreach (var c in conditions)
        {
            rows.Add(new Row(c.Metric, c.Op.ToSymbol(), c.Threshold, c.Actual));
        }

        return JsonSerializer.Serialize(rows, Options);
    }

    public static IReadOnlyList<EvaluatedCondition> Deserialize(string json)
    {
        var rows = JsonSerializer.Deserialize<List<Row>>(json, Options) ?? [];
        var conditions = new List<EvaluatedCondition>(rows.Count);

        foreach (var row in rows)
        {
            conditions.Add(new EvaluatedCondition(
                row.metric,
                ComparatorExtensions.FromSymbol(row.op),
                row.threshold,
                row.actual));
        }

        return conditions;
    }

    private sealed record Row(string metric, string op, double threshold, double actual);
}
