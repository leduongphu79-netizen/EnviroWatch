using System.Diagnostics;
using System.Globalization;
using System.Text;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Hosting;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// So TRỰC TIẾP với <c>toFixed</c> của Node trên cùng các giá trị (truyền dưới dạng bit IEEE-754 để không có bước phân tích số nào xen vào),
/// cho từng số chữ số lẻ mà 13 metric dùng. Không có Node thì test đỏ, không bỏ qua.
/// </summary>
public class JsToFixedParityTests
{
    private const int RandomCasesPerDecimals = 12_000;
    private const int MaxMagnitude = 100_000; // trần dải metric lớn nhất (co)

    private const string NodeScript = """
        const lines = require('fs').readFileSync(0, 'utf8').trim().split('\n');
        const view = new DataView(new ArrayBuffer(8));
        const out = [];
        for (const line of lines) {
          const [hex, decimals] = line.split(' ');
          view.setBigUint64(0, BigInt('0x' + hex));
          out.push(view.getFloat64(0).toFixed(Number(decimals)));
        }
        process.stdout.write(out.join('\n'));
        """;

    private static IEnumerable<int> DecimalsInUse => MetricDefinitions.Ordered.Select(d => d.Decimals).Distinct().Order();

    private static string[] NodeToFixed(IReadOnlyList<(double Value, int Decimals)> cases)
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add(NodeScript);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var input = new StringBuilder(cases.Count * 20);
        foreach (var (value, decimals) in cases)
        {
            input.Append(BitConverter.DoubleToInt64Bits(value).ToString("x16", CultureInfo.InvariantCulture)).Append(' ').Append(decimals).Append('\n');
        }

        process.StandardInput.Write(input.ToString());
        process.StandardInput.Close();
        Assert.True(process.WaitForExit(120_000), "node did not finish");
        Assert.True(process.ExitCode == 0, stderr.Result);
        return stdout.Result.Split('\n');
    }

    private static void AssertMatchesNode(IReadOnlyList<(double Value, int Decimals)> cases)
    {
        Assert.NotEmpty(cases);
        var expected = NodeToFixed(cases);
        Assert.Equal(cases.Count, expected.Length);

        var mismatches = cases
            .Select((c, i) => (c.Value, c.Decimals, Node: expected[i], Ours: JsNumberFormat.ToFixed(c.Value, c.Decimals)))
            .Where(r => r.Node != r.Ours)
            .ToList();

        Assert.True(
            mismatches.Count == 0,
            $"{mismatches.Count} of {cases.Count} differ, first: " +
            string.Join("; ", mismatches.Take(8).Select(m => $"{m.Value:R} ({m.Decimals}) node={m.Node} ours={m.Ours}")));
    }

    [Fact]
    public void The_metrics_use_at_least_one_number_of_decimals()
    {
        Assert.Contains(0, DecimalsInUse);
        Assert.Contains(1, DecimalsInUse);
    }

    [Fact]
    public void Random_values_match_node_for_every_decimals_in_use()
    {
        var random = new Random(20261109);
        var cases = new List<(double, int)>();
        foreach (var decimals in DecimalsInUse)
        {
            for (var i = 0; i < RandomCasesPerDecimals; i++)
            {
                var sign = i % 2 == 0 ? 1 : -1;
                var value = (i % 4) switch
                {
                    0 => random.NextDouble() * MaxMagnitude,
                    1 => random.NextDouble(),
                    2 => Math.Round(random.NextDouble() * 1000, decimals + 1), // cùng dạng số simulator phát ra
                    _ => RandomBits(random),
                };
                cases.Add((sign * value, decimals));
            }
        }

        Assert.True(cases.Count >= RandomCasesPerDecimals * DecimalsInUse.Count());
        AssertMatchesNode(cases);
    }

    private static double RandomBits(Random random)
    {
        while (true)
        {
            var value = BitConverter.Int64BitsToDouble(random.NextInt64());
            if (double.IsFinite(value) && Math.Abs(value) < 1e21)
            {
                return Math.Abs(value);
            }
        }
    }

    /// <summary>Điểm giữa biểu diễn được chính xác ở d chữ số lẻ: mọi m / 2^(d+1) với m lẻ.</summary>
    private static IEnumerable<double> ExactMidpoints(int decimals)
    {
        var denominator = 1L << (decimals + 1);
        for (long m = 1; m <= MaxMagnitude * denominator; m += 2)
        {
            yield return (double)m / denominator;
        }
    }

    [Fact]
    public void Every_exact_midpoint_matches_node_positive_and_negative()
    {
        var cases = new List<(double, int)>();
        foreach (var decimals in DecimalsInUse)
        {
            foreach (var midpoint in ExactMidpoints(decimals))
            {
                cases.Add((midpoint, decimals));
                cases.Add((-midpoint, decimals));
            }
        }

        AssertMatchesNode(cases);
    }

    [Fact]
    public void The_neighbours_of_midpoints_and_decimal_looking_ties_match_node()
    {
        var cases = new List<(double, int)>();
        foreach (var decimals in DecimalsInUse)
        {
            foreach (var midpoint in ExactMidpoints(decimals).Where((_, i) => i % 97 == 0))
            {
                cases.Add((Math.BitIncrement(midpoint), decimals));
                cases.Add((Math.BitDecrement(midpoint), decimals));
                cases.Add((-Math.BitDecrement(midpoint), decimals));
            }

            // 0.05, 0.15, 0.35, 1.005...: nhìn như điểm giữa nhưng giá trị nhị phân lệch.
            for (var i = 0; i < 20_000; i++)
            {
                cases.Add(((i / 100.0) + 0.05, decimals));
                cases.Add(((i / 1000.0) + 0.005, decimals));
            }
        }

        AssertMatchesNode(cases);
    }

    [Fact]
    public void Zero_and_values_that_round_to_zero_match_node()
    {
        double[] values = [0, -0.0, double.Epsilon, -double.Epsilon, 1e-20, -1e-20, 0.04, -0.04, 0.4, -0.4, 0.5, -0.5, 0.25, -0.25, 0.05, -0.05];
        var cases = DecimalsInUse.SelectMany(decimals => values.Select(v => (v, decimals))).ToList();

        AssertMatchesNode(cases);
    }

    [Theory]
    [InlineData(0.35, 1, "0.3")]
    [InlineData(8.25, 1, "8.3")]
    [InlineData(7.25, 1, "7.3")]
    [InlineData(64.5, 0, "65")]
    [InlineData(48.5, 0, "49")]
    [InlineData(402.5, 0, "403")]
    [InlineData(-8.25, 1, "-8.3")]
    [InlineData(-0.04, 1, "-0.0")]
    [InlineData(-0.0, 1, "0.0")]
    [InlineData(162d, 0, "162")]
    public void The_api_display_uses_the_same_rounding(double value, int decimals, string expected)
    {
        Assert.Equal(expected, CurrentResponse.Display(value, decimals));
    }
}
