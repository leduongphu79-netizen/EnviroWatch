namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Một điều kiện đã được đánh giá: ngưỡng của luật cộng giá trị đo thực tế.
/// Tương ứng phần tử của <c>alert.conditions</c> trong prototype (<c>{metric, op, value, actual}</c>).
/// </summary>
public sealed record EvaluatedCondition(string Metric, Comparator Op, double Threshold, double Actual);
