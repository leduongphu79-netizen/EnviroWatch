namespace EnviroWatch.Ingestion.Worker.Domain.Simulation;

/// <summary>
/// Phép làm tròn theo ngữ nghĩa JavaScript. <c>Math.round</c> của JS làm tròn nửa về +∞
/// (2.5 → 3, -2.5 → -2), khác <see cref="Math.Round(double)"/> mặc định của .NET (banker's).
/// </summary>
public static class JsMath
{
    /// <summary>JS <c>Math.round(x)</c>.</summary>
    public static double Round(double x)
    {
        var floor = Math.Floor(x);
        return x - floor >= 0.5 ? floor + 1 : floor;
    }

    /// <summary><c>round(value, decimals)</c> của <c>prototype/src/metrics.js</c>.</summary>
    public static double Round(double value, int decimals)
    {
        var f = Math.Pow(10, decimals);
        return Round(value * f) / f;
    }
}
