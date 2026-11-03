namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Ảnh chụp giá trị mới nhất của các metric trong một region — tương đương tham số
/// <c>latest</c> của <c>evaluate(latest)</c> trong prototype.
/// </summary>
/// <remarks>
/// Prototype luôn có snapshot đầy đủ 13 metric vì Ingestor poll một lượt. Alert Service nhận
/// từng metric một qua message nên snapshot có thể thiếu metric — khi đó luật cần metric ấy
/// không bao giờ kích hoạt.
/// </remarks>
public sealed class MetricSnapshot
{
    public static readonly MetricSnapshot Empty = new(new Dictionary<string, double>(StringComparer.Ordinal));

    private readonly IReadOnlyDictionary<string, double> _values;

    public MetricSnapshot(IReadOnlyDictionary<string, double> values) => _values = values;

    public IReadOnlyDictionary<string, double> Values => _values;

    public int Count => _values.Count;

    public bool TryGet(string metric, out double value) => _values.TryGetValue(metric, out value);

    public MetricSnapshot With(string metric, double value)
    {
        var next = new Dictionary<string, double>(_values, StringComparer.Ordinal)
        {
            [metric] = value
        };

        return new MetricSnapshot(next);
    }

    /// <summary>Tiện ích cho test: <c>MetricSnapshot.Of(("aqi", 162), ("humidity", 92))</c>.</summary>
    public static MetricSnapshot Of(params (string Metric, double Value)[] values)
    {
        var dict = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var (metric, value) in values)
        {
            dict[metric] = value;
        }

        return new MetricSnapshot(dict);
    }
}
