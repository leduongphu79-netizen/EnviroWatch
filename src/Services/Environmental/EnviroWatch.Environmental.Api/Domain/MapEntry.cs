using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Environmental.Api.Domain;

/// <param name="Category">Category của AQI; <see cref="Domain.Category.NoData"/> khi chưa có AQI.</param>
/// <param name="WindDirectionDegrees">MÔ PHỎNG (design §6.1, câu 2) — API luôn gắn <c>simulated: true</c>.</param>
/// <param name="ActiveAlerts">
/// Luôn null ở Phase 1 (design §13, câu 1): dữ liệu ở alert_db, và đếm từ event khi chưa có AlertResolved sẽ sai.
/// null chứ không phải 0, vì 0 là khẳng định sai rằng "không có alert".
/// </param>
public sealed record MapEntry(
    Region Region,
    LatestReading? Aqi,
    Category Category,
    double? Pm25,
    double? Temperature,
    double? Humidity,
    double? Wind,
    int WindDirectionDegrees,
    int? ActiveAlerts);
