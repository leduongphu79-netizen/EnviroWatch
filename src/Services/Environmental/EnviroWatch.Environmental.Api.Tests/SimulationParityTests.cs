using EnviroWatch.Environmental.Api.Domain.Simulation;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// Parity tuyệt đối với prototype JS (design §13, câu 2). Giá trị kỳ vọng tính sẵn bằng node v24.16.0 từ thư mục gốc repo:
/// <code>
/// node --input-type=module -e "
///   import { hash, mulberry32, SimulatedAdapter } from './prototype/src/adapters/simulated.js';
///   import { activeFires } from './prototype/src/fires.js';
///   console.log(['hanoi','delhi','sumatra:20399',''].map(hash));
///   const r = mulberry32(12345); console.log(r(), r(), r());
///   for (const s of ['hanoi','hcmc','delhi','tokyo'])
///     console.log(s, ['2026-11-07T00:00:00Z','2026-11-07T03:17:00Z','2026-11-07T16:59:00Z']
///       .map(t => SimulatedAdapter.windDirectionFor({ id: s }, new Date(t))));
///   const f = activeFires(new Date('2026-11-07T10:00:00Z'));
///   console.log(f.length, JSON.stringify(f[0]), JSON.stringify(f[1]), JSON.stringify(f.at(-1)));"
/// </code>
/// </summary>
public class SimulationParityTests
{
    [Theory]
    [InlineData("hanoi", 439543240u)]
    [InlineData("delhi", 1253844285u)]
    [InlineData("sumatra:20399", 1621535699u)]
    [InlineData("", 2166136261u)]
    public void Hash_matches_prototype(string text, uint expected)
    {
        Assert.Equal(expected, DeterministicRandom.Hash(text));
    }

    [Fact]
    public void Mulberry32_matches_prototype_bit_for_bit()
    {
        var rnd = DeterministicRandom.Mulberry32(12345);
        Assert.Equal(0.9797282677609473, rnd());
        Assert.Equal(0.3067522644996643, rnd());
        Assert.Equal(0.484205421525985, rnd());
    }

    [Theory]
    [InlineData("hanoi", 209, 232, 328)]
    [InlineData("hcmc", 161, 184, 280)]
    [InlineData("delhi", 334, 357, 93)]
    [InlineData("tokyo", 282, 305, 41)]
    public void Wind_direction_matches_prototype(string slug, int at0000, int at0317, int at1659)
    {
        Assert.Equal(at0000, WindDirectionSimulator.For(slug, DateTimeOffset.Parse("2026-11-07T00:00:00Z")));
        Assert.Equal(at0317, WindDirectionSimulator.For(slug, DateTimeOffset.Parse("2026-11-07T03:17:00Z")));
        Assert.Equal(at1659, WindDirectionSimulator.For(slug, DateTimeOffset.Parse("2026-11-07T16:59:00Z")));
    }

    [Fact]
    public void Fires_match_prototype()
    {
        var report = FireHotspotSimulator.For(DateTimeOffset.Parse("2026-11-07T10:00:00Z"));

        Assert.Equal(new DateOnly(2026, 11, 7), report.GeneratedFor);
        Assert.Equal(77, report.Hotspots.Count);
        Assert.Equal(new FireHotspot("sumatra-0", -2.3470302037894726, 99.1014424287714, 343, 32, "sumatra"), report.Hotspots[0]);
        Assert.Equal(new FireHotspot("sumatra-1", -1.5144720198586583, 99.24757507117465, 342, 73, "sumatra"), report.Hotspots[1]);
        Assert.Equal(new FireHotspot("ngindia-9", 26.1303409144748, 82.8717215177603, 344, 63, "ngindia"), report.Hotspots[^1]);
    }

    [Fact]
    public void Fires_are_stable_within_a_utc_day_and_change_the_next_day()
    {
        var morning = FireHotspotSimulator.For(DateTimeOffset.Parse("2026-11-07T00:00:00Z"));
        var night = FireHotspotSimulator.For(DateTimeOffset.Parse("2026-11-07T23:59:59Z"));
        var tomorrow = FireHotspotSimulator.For(DateTimeOffset.Parse("2026-11-08T00:00:00Z"));

        Assert.Equal(morning.Hotspots, night.Hotspots);
        Assert.NotEqual(morning.Hotspots, tomorrow.Hotspots);
        Assert.Equal(new DateOnly(2026, 11, 8), tomorrow.GeneratedFor);
    }

    [Theory]
    [InlineData(2.5, 3)]
    [InlineData(-2.5, -2)]
    [InlineData(0.4, 0)]
    public void JsRound_is_half_up_like_javascript(double value, double expected)
    {
        Assert.Equal(expected, DeterministicRandom.JsRound(value));
    }
}
