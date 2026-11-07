using Microsoft.Extensions.Options;

namespace EnviroWatch.Environmental.Api;

/// <summary>Cấu hình <c>Environmental:*</c> (biến môi trường <c>Environmental__*</c>).</summary>
public sealed class EnvironmentalOptions
{
    public const string SectionName = "Environmental";

    /// <summary>
    /// Số đo cũ hơn mốc này bị đánh <c>stale</c> trong <c>current</c>. 30 phút = 2× chu kỳ Ingestion, khớp
    /// <c>Alert:ReadingTtl</c>: bằng đúng chu kỳ thì giá trị sẽ chập chờn stale ngay trước lượt poll kế.
    /// </summary>
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Dung sai lệch đồng hồ giữa container; message có Timestamp xa hơn thế vào tương lai bị bỏ.</summary>
    public TimeSpan FutureTolerance { get; set; } = TimeSpan.FromMinutes(5);
}

public sealed class EnvironmentalOptionsValidator : IValidateOptions<EnvironmentalOptions>
{
    public ValidateOptionsResult Validate(string? name, EnvironmentalOptions options)
    {
        var errors = new List<string>();
        if (options.StaleAfter <= TimeSpan.Zero)
        {
            errors.Add("Environmental:StaleAfter phải > 0.");
        }

        if (options.FutureTolerance < TimeSpan.Zero)
        {
            errors.Add("Environmental:FutureTolerance không được âm.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
