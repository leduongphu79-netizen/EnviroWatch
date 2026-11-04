namespace EnviroWatch.Ingestion.Worker.Domain.Simulation;

/// <summary>
/// FNV-1a 32-bit và mulberry32 — port bit-exact của <c>hash</c> / <c>mulberry32</c> trong
/// <c>prototype/src/adapters/simulated.js</c>. <c>Math.imul</c> và <c>&gt;&gt;&gt;</c> của JS tương đương
/// phép nhân / dịch trên <see cref="uint"/> với tràn số bao vòng (unchecked).
/// </summary>
public static class DeterministicRandom
{
    /// <summary>FNV-1a 32-bit trên các code unit UTF-16 (giống <c>charCodeAt</c>).</summary>
    public static uint Hash(string text)
    {
        var h = 2166136261u;
        foreach (var c in text)
        {
            h ^= c;
            h = unchecked(h * 16777619u);
        }

        return h;
    }

    /// <summary>Bộ sinh mulberry32: trả hàm cho số thực trong [0, 1).</summary>
    public static Func<double> Mulberry32(uint seed)
    {
        var a = seed;
        return () =>
        {
            a = unchecked(a + 0x6D2B79F5u);
            var t = a;
            t = unchecked((t ^ (t >> 15)) * (t | 1u));
            t ^= unchecked(t + (t ^ (t >> 7)) * (t | 61u));
            return (t ^ (t >> 14)) / 4294967296.0;
        };
    }
}
