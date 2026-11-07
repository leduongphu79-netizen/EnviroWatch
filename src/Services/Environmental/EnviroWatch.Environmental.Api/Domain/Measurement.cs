namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Một số đo đã qua validate, sẵn sàng ghi vào <c>readings</c>.</summary>
/// <param name="RecordedAt">UTC, đã cắt về micro giây (<see cref="TimePrecision"/>).</param>
/// <param name="ReceivedAt">Giờ server nhận — chỉ để đo độ trễ / soi message tới trễ.</param>
public sealed record Measurement(
    Guid RegionId,
    string Metric,
    DateTimeOffset RecordedAt,
    double Value,
    string Unit,
    string Source,
    DateTimeOffset ReceivedAt);
