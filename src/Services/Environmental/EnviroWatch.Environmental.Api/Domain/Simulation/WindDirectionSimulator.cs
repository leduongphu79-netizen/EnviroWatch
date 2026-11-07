namespace EnviroWatch.Environmental.Api.Domain.Simulation;

/// <summary>
/// Hướng gió MÔ PHỎNG cho lớp mũi tên trên bản đồ — port <c>SimulatedAdapter.windDirectionFor</c>.
/// Contract không chở hướng gió (design §6.1), nên API luôn gắn <c>simulated: true</c> bên cạnh giá trị này.
/// </summary>
public static class WindDirectionSimulator
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    /// <param name="slug">
    /// Prototype băm <c>region.id</c>, mà id của prototype CHÍNH LÀ slug — nên phải băm slug, không phải Guid.
    /// </param>
    /// <returns>Độ, 0..360. Giữ nguyên khả năng trả 360 (khi làm tròn 359.5+) để khớp prototype tuyệt đối.</returns>
    public static int For(string slug, DateTimeOffset now)
    {
        // Prototype dịch sang giờ Việt Nam rồi đọc giờ/phút "UTC" của mốc đã dịch.
        var local = now.ToUniversalTime() + VietnamOffset;
        var hours = local.Hour + local.Minute / 60.0;
        var degrees = ((DeterministicRandom.Hash(slug) % 360) + hours * 7 + 360) % 360;
        return (int)DeterministicRandom.JsRound(degrees);
    }
}
