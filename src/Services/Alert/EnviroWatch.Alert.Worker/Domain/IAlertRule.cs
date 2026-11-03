namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>Một luật cảnh báo. Tương ứng một phần tử của <c>RULES</c> trong prototype.</summary>
public interface IAlertRule
{
    /// <summary>Guid đưa lên message bus, lấy từ <see cref="AlertRuleIds"/>.</summary>
    Guid Id { get; }

    /// <summary>Mã chuỗi của prototype, ví dụ <c>aqi-unhealthy</c>.</summary>
    string Code { get; }

    string Name { get; }

    /// <summary><see cref="AlertSeverity.Warning"/> hoặc <see cref="AlertSeverity.Critical"/>.</summary>
    string Severity { get; }

    string Advice { get; }

    /// <summary>Phải thỏa TẤT CẢ điều kiện thì luật mới kích hoạt.</summary>
    IReadOnlyList<AlertCondition> Conditions { get; }

    /// <summary>Nhiều hơn một điều kiện thì là luật composite (prototype: <c>rule.all.length &gt; 1</c>).</summary>
    bool IsComposite { get; }
}
