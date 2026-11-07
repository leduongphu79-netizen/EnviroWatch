using EnviroWatch.Environmental.Api.Domain;

namespace EnviroWatch.Environmental.Api.Tests;

public class RequestParsingTests
{
    [Theory]
    [InlineData("hanoi", "hanoi")]
    [InlineData("delhi", "delhi")]
    [InlineData("b0000001-0000-4000-8000-000000000001", "hanoi")]
    [InlineData("B0000001-0000-4000-8000-000000000026", "delhi")] // Guid không phân biệt hoa/thường
    public void Resolves_slug_or_guid(string raw, string slug)
    {
        var (status, region) = RegionResolver.Resolve(raw);
        Assert.Equal(LookupStatus.Found, status);
        Assert.Equal(slug, region!.Slug);
    }

    [Theory]
    [InlineData("atlantis")]
    [InlineData("b0000001-0000-4000-8000-000000000099")] // đúng định dạng, không có trong catalog
    public void Well_formed_but_unknown_is_not_found(string raw)
    {
        Assert.Equal(LookupStatus.NotFound, RegionResolver.Resolve(raw).Status);
    }

    [Theory]
    [InlineData("b0000001-0000-4000-8000-00000000zz01")] // hình dạng Guid, ký tự sai
    [InlineData("b0000001-0000-4000-8000-0000000000-1")]
    [InlineData("HANOI")]
    [InlineData("Hanoi")]
    [InlineData("1hanoi")]
    [InlineData("ha noi")]
    [InlineData("hanoi;drop")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 33 ký tự
    public void Malformed_identifier_is_invalid(string? raw)
    {
        Assert.Equal(LookupStatus.Invalid, RegionResolver.Resolve(raw).Status);
    }

    [Theory]
    [InlineData(null, 24)]
    [InlineData("1", 1)]
    [InlineData("24", 24)]
    [InlineData("720", 720)]
    [InlineData("0024", 24)]
    public void Valid_hours(string? hours, int expected)
    {
        var (request, error) = HistoryRequestParser.Parse("pm25", hours);
        Assert.Equal(HistoryRequestError.None, error);
        Assert.Equal(expected, request!.Hours);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("721")]
    [InlineData("1.5")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData(" 5")]
    [InlineData("")]
    [InlineData("99999999999999999999")]
    [InlineData("1e2")]
    public void Invalid_hours(string hours)
    {
        Assert.Equal(HistoryRequestError.InvalidHours, HistoryRequestParser.Parse("pm25", hours).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("radon")]
    [InlineData("PM25")]
    public void Invalid_or_missing_metric(string? metric)
    {
        Assert.Equal(HistoryRequestError.InvalidMetric, HistoryRequestParser.Parse(metric, "24").Error);
    }
}
