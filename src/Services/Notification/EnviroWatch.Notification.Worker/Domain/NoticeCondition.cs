namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Một điều kiện đã được kiểm tra (metric thuộc whitelist, số hữu hạn, comparator hợp lệ).</summary>
public sealed record NoticeCondition(string Metric, double Value, double Threshold, string Comparator);
