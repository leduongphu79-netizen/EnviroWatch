namespace EnviroWatch.Environmental.Api.Domain.Simulation;

/// <summary>
/// Port từng bit của <c>hash()</c> (FNV-1a 32-bit trên mã UTF-16) và <c>mulberry32()</c> trong
/// <c>prototype/src/adapters/simulated.js</c>. Viết riêng ở Environmental, KHÔNG dùng bản của Ingestion
/// (design §13, câu 2: không tham chiếu project của service khác).
/// </summary>
public static class DeterministicRandom
{
    /// <summary>FNV-1a 32-bit. <c>Math.imul</c> của JS = nhân uint32 tràn số.</summary>
    public static uint Hash(string text)
    {
        unchecked
        {
            var h = 2166136261u;
            foreach (var c in text)
            {
                h ^= c;
                h *= 16777619u;
            }

            return h;
        }
    }

    /// <summary>Trả hàm sinh số trong [0, 1), cùng chuỗi giá trị với <c>mulberry32(seed)</c> của JS.</summary>
    public static Func<double> Mulberry32(uint seed)
    {
        var a = seed;
        return () =>
        {
            unchecked
            {
                a += 0x6D2B79F5u;
                var t = a;
                t = (t ^ (t >> 15)) * (t | 1u);
                t ^= t + (t ^ (t >> 7)) * (t | 61u);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        };
    }

    /// <summary>
    /// <c>Math.round</c> của JS (nửa làm tròn lên +∞). <see cref="Math.Round(double)"/> mặc định làm tròn
    /// kiểu ngân hàng (2.5 → 2) nên sẽ lệch prototype.
    /// </summary>
    public static double JsRound(double value) => Math.Floor(value + 0.5);
}
