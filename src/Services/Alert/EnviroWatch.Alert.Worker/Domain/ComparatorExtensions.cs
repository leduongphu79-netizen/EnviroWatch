namespace EnviroWatch.Alert.Worker.Domain;

public static class ComparatorExtensions
{
    /// <summary>Ký hiệu đưa lên message bus (field <c>Comparator</c> của CompositeAlertCondition).</summary>
    public static string ToSymbol(this Comparator op) => op switch
    {
        Comparator.Gte => ">=",
        Comparator.Gt => ">",
        Comparator.Lte => "<=",
        Comparator.Lt => "<",
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "Comparator không hỗ trợ.")
    };

    public static Comparator FromSymbol(string symbol) => symbol switch
    {
        ">=" => Comparator.Gte,
        ">" => Comparator.Gt,
        "<=" => Comparator.Lte,
        "<" => Comparator.Lt,
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Ký hiệu so sánh không hợp lệ.")
    };

    public static bool Holds(this Comparator op, double actual, double threshold) => op switch
    {
        Comparator.Gte => actual >= threshold,
        Comparator.Gt => actual > threshold,
        Comparator.Lte => actual <= threshold,
        Comparator.Lt => actual < threshold,
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "Comparator không hỗ trợ.")
    };
}
