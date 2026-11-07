using EnviroWatch.Environmental.Api.Domain;

namespace EnviroWatch.Environmental.Api.Tests;

public class BucketPlannerTests
{
    [Theory]
    [InlineData(1, 15)]
    [InlineData(24, 15)]
    [InlineData(49, 15)]   // ceil(196)+1 = 197 ≤ 200
    [InlineData(50, 30)]   // 15 phút sẽ là 201 điểm
    [InlineData(99, 30)]
    [InlineData(100, 60)]
    [InlineData(168, 60)]
    [InlineData(199, 60)]
    [InlineData(200, 180)]
    [InlineData(597, 180)]
    [InlineData(598, 360)]
    [InlineData(720, 360)]
    public void Chooses_the_smallest_width_that_fits(int hours, int minutes)
    {
        Assert.Equal(TimeSpan.FromMinutes(minutes), BucketPlanner.ChooseWidth(hours));
    }

    [Fact]
    public void Every_allowed_hours_value_stays_within_MaxPoints()
    {
        for (var h = HistoryRequestParser.MinHours; h <= HistoryRequestParser.MaxHours; h++)
        {
            var width = BucketPlanner.ChooseWidth(h);
            Assert.True(BucketPlanner.MaxBucketCount(TimeSpan.FromHours(h), width) <= BucketPlanner.MaxPoints, $"hours={h}");
        }
    }

    [Theory]
    [InlineData("2026-11-07T03:15:02Z", 15, "2026-11-07T03:15:00Z")]
    [InlineData("2026-11-07T03:14:59.999999Z", 15, "2026-11-07T03:00:00Z")]
    [InlineData("2026-11-07T03:15:00Z", 15, "2026-11-07T03:15:00Z")] // đúng biên → bucket mới
    [InlineData("2026-11-07T05:59:00Z", 180, "2026-11-07T03:00:00Z")]
    [InlineData("2026-11-07T23:59:59Z", 360, "2026-11-07T18:00:00Z")]
    [InlineData("1999-12-31T23:50:00Z", 15, "1999-12-31T23:45:00Z")] // trước gốc: floor, không làm tròn về 0
    public void Floor_aligns_to_midnight_utc_like_date_bin(string at, int minutes, string expected)
    {
        var floored = BucketPlanner.Floor(DateTimeOffset.Parse(at), TimeSpan.FromMinutes(minutes));
        Assert.Equal(DateTimeOffset.Parse(expected), floored);
    }

    [Theory]
    [InlineData(15, "PT15M")]
    [InlineData(30, "PT30M")]
    [InlineData(60, "PT1H")]
    [InlineData(360, "PT6H")]
    public void Iso_duration(int minutes, string iso)
    {
        Assert.Equal(iso, BucketPlanner.ToIso(TimeSpan.FromMinutes(minutes)));
    }
}
