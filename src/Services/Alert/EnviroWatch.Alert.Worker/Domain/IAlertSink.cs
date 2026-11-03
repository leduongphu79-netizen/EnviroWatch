namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Đích đến của alert sau khi tracker đã quyết raise / resolve — trừu tượng hóa callback
/// <c>onRaised</c> của prototype. Nhờ interface này mà lớp logic không biết gì về RabbitMQ.
/// </summary>
/// <remarks>
/// Bước 2 dùng test double ghi lại vào list; Bước 3 dùng bản MassTransit publish ra bus.
/// </remarks>
public interface IAlertSink
{
    Task AlertRaisedAsync(RaisedAlert alert, CancellationToken ct = default);

    /// <summary>
    /// Hiện chỉ ghi DB + log, KHÔNG publish message (contract chưa có <c>AlertResolved</c>).
    /// Chỗ cắm sẵn cho Phase 2 — xem §9.1 của docs/alert-service-design.md.
    /// </summary>
    Task AlertResolvedAsync(ResolvedAlert alert, CancellationToken ct = default);
}
