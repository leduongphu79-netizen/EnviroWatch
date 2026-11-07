namespace EnviroWatch.Environmental.Api.Domain.Simulation;

/// <param name="Frp">Fire Radiative Power (MW) — trường NASA FIRMS dùng để định cỡ điểm trên bản đồ.</param>
public sealed record FireHotspot(string Id, double Lat, double Lon, int Brightness, int Frp, string Zone);
