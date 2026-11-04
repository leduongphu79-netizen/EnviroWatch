namespace EnviroWatch.Ingestion.Worker.Domain.Simulation;

/// <summary>US EPA AQI từ PM2.5 (breakpoint 2024) — port <c>pm25ToAqi</c> của <c>prototype/src/metrics.js</c>.</summary>
public static class AqiCalculator
{
    private static readonly (double CLo, double CHi, double ILo, double IHi)[] Pm25Breakpoints =
    [
        (0.0, 9.0, 0, 50),
        (9.1, 35.4, 51, 100),
        (35.5, 55.4, 101, 150),
        (55.5, 125.4, 151, 200),
        (125.5, 225.4, 201, 300),
        (225.5, 325.4, 301, 500),
    ];

    public static int Pm25ToAqi(double concentration)
    {
        var c = Math.Floor(Math.Max(0, concentration) * 10) / 10; // cắt về 0.1 như EPA
        foreach (var (cLo, cHi, iLo, iHi) in Pm25Breakpoints)
        {
            if (c <= cHi)
            {
                return (int)JsMath.Round((iHi - iLo) / (cHi - cLo) * (c - cLo) + iLo);
            }
        }

        return 500;
    }
}
