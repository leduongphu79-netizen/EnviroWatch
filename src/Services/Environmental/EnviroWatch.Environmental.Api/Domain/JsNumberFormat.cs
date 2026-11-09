using System.Globalization;
using System.Numerics;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// <c>Number.prototype.toFixed</c> của JavaScript, tính trên giá trị nhị phân CHÍNH XÁC của double: lấy số nguyên n sao cho
/// n / 10^f gần x nhất, nếu hai số cách đều thì lấy số lớn hơn. Không dùng <c>Math.Round(…, AwayFromZero)</c> vì hàm đó làm việc trên
/// biểu diễn đã làm tròn (0.35 ra 0.4, còn JS ra "0.3" vì giá trị thật là 0.34999…), và không dùng <c>ToString("F1")</c> vì điểm giữa đúng
/// (8.25, 64.5) cho kết quả khác prototype.
/// </summary>
public static class JsNumberFormat
{
    private const int MantissaBits = 52;
    private const long MantissaMask = (1L << MantissaBits) - 1;
    private const int ExponentBias = 1075;

    public static string ToFixed(double value, int decimals)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);

        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "Infinity" : "-Infinity";
        }

        // JS bỏ định dạng cố định từ 1e21 trở lên; ngoài mọi dải metric, chỉ cần không ném lỗi.
        if (Math.Abs(value) >= 1e21)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        var scaled = RoundHalfUp(Math.Abs(value), decimals);
        var digits = scaled.ToString(CultureInfo.InvariantCulture);
        if (decimals > 0)
        {
            digits = digits.PadLeft(decimals + 1, '0');
            digits = $"{digits[..^decimals]}.{digits[^decimals..]}";
        }

        // Như JS: -0 không có dấu, nhưng số âm làm tròn về 0 thì có ("-0.0").
        return value < 0 ? $"-{digits}" : digits;
    }

    /// <summary>floor(x·10^d + 1/2) bằng số nguyên lớn, x không âm và hữu hạn.</summary>
    private static BigInteger RoundHalfUp(double x, int decimals)
    {
        var bits = BitConverter.DoubleToInt64Bits(x);
        var exponent = (int)(bits >> MantissaBits) & 0x7FF;
        var mantissa = bits & MantissaMask;
        if (exponent == 0)
        {
            exponent = 1;
        }
        else
        {
            mantissa |= 1L << MantissaBits;
        }

        exponent -= ExponentBias;
        var numerator = mantissa * BigInteger.Pow(10, decimals);
        if (exponent >= 0)
        {
            return numerator << exponent;
        }

        var denominator = BigInteger.One << -exponent;
        return ((numerator * 2) + denominator) / (denominator * 2);
    }
}
