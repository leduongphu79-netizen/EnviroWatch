namespace EnviroWatch.Environmental.Api.Domain.Simulation;

/// <param name="GeneratedFor">Ngày UTC mà bộ điểm được gieo — đổi mỗi ngày, ổn định trong ngày.</param>
public sealed record FireReport(DateOnly GeneratedFor, IReadOnlyList<FireHotspot> Hotspots);
