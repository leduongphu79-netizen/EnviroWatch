using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api;

/// <summary>
/// Cấu hình <c>Identity:*</c> (biến môi trường <c>Identity__*</c>). Không chứa bí mật nào. Tên lớp tránh trùng
/// <c>Microsoft.AspNetCore.Identity.IdentityOptions</c> của shared framework.
/// </summary>
public sealed class IdentityServiceOptions
{
    public const string SectionName = "Identity";

    public PasswordOptions Password { get; set; } = new();

    public RefreshTokenOptions RefreshToken { get; set; } = new();

    public LoginThrottleOptions LoginThrottle { get; set; } = new();

    public SubscriptionOptions Subscriptions { get; set; } = new();

    public MaintenanceOptions Maintenance { get; set; } = new();

    public ApiKeyOptions ApiKeys { get; set; } = new();

    public SubscriptionSyncOptions SubscriptionSync { get; set; } = new();
}

public sealed class SubscriptionSyncOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Độ trễ đồng bộ tối đa khi hệ thống khỏe. Cùng <see cref="BatchSize"/> là giới hạn tốc độ: 100 / 5 s = 20 user/giây.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    public int BatchSize { get; set; } = 100;

    /// <summary>Thời gian chờ broker cho mỗi message; broker sập thì publish không được treo vô hạn.</summary>
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(60);
}

public sealed class ApiKeyOptions
{
    /// <summary>Số key CÒN HIỆU LỰC tối đa mỗi người (key đã thu hồi không tính).</summary>
    public int MaxActivePerUser { get; set; } = 5;
}

public sealed class PasswordOptions
{
    /// <summary>
    /// Cost BCrypt (2^n vòng). 12 đã đo trên máy dev ở Bước 2 (design §18). Validator chỉ nhận 10..14: dưới 10 là quá yếu,
    /// trên 14 là ~1 giây mỗi lần đăng nhập — một mục tiêu DoS CPU.
    /// </summary>
    public int WorkFactor { get; set; } = 12;
}

public sealed class RefreshTokenOptions
{
    /// <summary>Hạn trượt: mỗi lần xoay vòng cấp hạn mới tính từ lúc đó (nhưng không vượt hạn tuyệt đối).</summary>
    public TimeSpan SlidingLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Hạn tuyệt đối của một họ token tính từ lần đăng nhập: sau đó phải nhập lại mật khẩu.</summary>
    public TimeSpan AbsoluteLifetime { get; set; } = TimeSpan.FromDays(30);
}

public sealed class LoginThrottleOptions
{
    public int MaxFailures { get; set; } = 5;

    public TimeSpan InitialLockout { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan MaxLockout { get; set; } = TimeSpan.FromMinutes(15);

    public TimeSpan ResetAfter { get; set; } = TimeSpan.FromHours(1);
}

public sealed class SubscriptionOptions
{
    /// <summary>Giới hạn số vùng mỗi người: chặn một tài khoản biến hệ thống thành máy phát mail hàng loạt (design §10).</summary>
    public int MaxPerUser { get; set; } = 10;
}

public sealed class MaintenanceOptions
{
    /// <summary>Chu kỳ xóa refresh token hết hạn và dòng throttle cũ.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);
}

public sealed class IdentityServiceOptionsValidator : IValidateOptions<IdentityServiceOptions>
{
    public ValidateOptionsResult Validate(string? name, IdentityServiceOptions o)
    {
        var errors = new List<string>();

        if (o.Password.WorkFactor is < 10 or > 14)
        {
            errors.Add("Identity:Password:WorkFactor phải trong khoảng 10..14.");
        }

        if (o.RefreshToken.SlidingLifetime <= TimeSpan.Zero || o.RefreshToken.SlidingLifetime > o.RefreshToken.AbsoluteLifetime)
        {
            errors.Add("Identity:RefreshToken:SlidingLifetime phải > 0 và ≤ AbsoluteLifetime.");
        }

        var t = o.LoginThrottle;
        if (t.MaxFailures < 1 || t.InitialLockout <= TimeSpan.Zero || t.MaxLockout < t.InitialLockout || t.ResetAfter <= TimeSpan.Zero)
        {
            errors.Add("Identity:LoginThrottle: MaxFailures ≥ 1, InitialLockout > 0, MaxLockout ≥ InitialLockout, ResetAfter > 0.");
        }

        if (o.Subscriptions.MaxPerUser is < 1 or > 28)
        {
            errors.Add("Identity:Subscriptions:MaxPerUser phải trong khoảng 1..28 (số vùng của RegionCatalog).");
        }

        if (o.ApiKeys.MaxActivePerUser is < 1 or > 50)
        {
            errors.Add("Identity:ApiKeys:MaxActivePerUser phải trong khoảng 1..50.");
        }

        if (o.Maintenance.Interval < TimeSpan.FromMinutes(1))
        {
            errors.Add("Identity:Maintenance:Interval phải ≥ 1 phút.");
        }

        var sync = o.SubscriptionSync;
        if (sync.PollInterval < TimeSpan.FromSeconds(1) || sync.PublishTimeout <= TimeSpan.Zero || sync.MaxBackoff < TimeSpan.FromSeconds(1))
        {
            errors.Add("Identity:SubscriptionSync: PollInterval ≥ 1 giây, PublishTimeout > 0, MaxBackoff ≥ 1 giây.");
        }

        if (sync.BatchSize is < 1 or > 1000)
        {
            errors.Add("Identity:SubscriptionSync:BatchSize phải trong khoảng 1..1000.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
