namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Phép so sánh của một điều kiện luật cảnh báo.
/// Tương ứng <c>OPS</c> trong <c>prototype/src/alerts.js</c>.
/// </summary>
public enum Comparator
{
    /// <summary>&gt;=</summary>
    Gte,

    /// <summary>&gt;</summary>
    Gt,

    /// <summary>&lt;=</summary>
    Lte,

    /// <summary>&lt;</summary>
    Lt
}
