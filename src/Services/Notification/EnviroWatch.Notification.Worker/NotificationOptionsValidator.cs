using System.Net.Mail;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Notification.Worker.Domain;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker;

/// <summary>Fail fast lúc startup (<c>ValidateOnStart</c>) khi cấu hình Notification sai.</summary>
public sealed class NotificationOptionsValidator : IValidateOptions<NotificationOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationOptions o)
    {
        var errors = new List<string>();

        if (o.EmailCooldown < TimeSpan.Zero)
        {
            errors.Add("Notification:EmailCooldown phải ≥ 0.");
        }

        if (o.Delivery.MaxAttempts is < 1 or > 100)
        {
            errors.Add("Notification:Delivery:MaxAttempts phải trong 1..100.");
        }

        if (o.Delivery.MaxAge <= TimeSpan.Zero)
        {
            errors.Add("Notification:Delivery:MaxAge phải > 0.");
        }

        if (o.Delivery.ClaimLease < TimeSpan.FromSeconds(10))
        {
            errors.Add("Notification:Delivery:ClaimLease phải ≥ 10 giây (lớn hơn Smtp:Timeout).");
        }

        if (o.RetrySweep.Interval < TimeSpan.FromSeconds(10))
        {
            errors.Add("Notification:RetrySweep:Interval phải ≥ 10 giây.");
        }

        if (o.RetrySweep.BatchSize is < 1 or > 1000)
        {
            errors.Add("Notification:RetrySweep:BatchSize phải trong 1..1000.");
        }

        var seen = new HashSet<(Guid, string)>();
        for (var i = 0; i < o.Seed.Subscriptions.Count; i++)
        {
            var s = o.Seed.Subscriptions[i];
            var at = $"Notification:Seed:Subscriptions:{i}";

            if (s.UserId == Guid.Empty)
            {
                errors.Add($"{at}:UserId bắt buộc.");
            }

            if (!IsValidEmail(s.Email))
            {
                errors.Add($"{at}:Email không hợp lệ.");
            }

            if (RegionCatalog.FindBySlug(s.Region) is null)
            {
                errors.Add($"{at}:Region '{TextSanitizer.ForLog(s.Region)}' không có trong RegionCatalog.");
            }

            if (!AlertSeverity.IsKnown(s.MinSeverity))
            {
                errors.Add($"{at}:MinSeverity phải là 'warning' hoặc 'critical'.");
            }

            foreach (var code in s.Rules ?? new List<string>())
            {
                if (AlertRuleDisplay.FindByCode(code) is null)
                {
                    errors.Add($"{at}:Rules chứa mã luật lạ '{TextSanitizer.ForLog(code)}'.");
                }
            }

            if (!seen.Add((s.UserId, s.Region)))
            {
                errors.Add($"{at}: trùng (UserId, Region).");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    /// <summary>Chỉ nhận addr-spec đơn giản: không ký tự điều khiển, không dấu cách / ngoặc / dấu phân cách.</summary>
    public static bool IsValidEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email)
        && email.Length <= 254
        && !email.Any(char.IsControl)
        && email.IndexOfAny([' ', '<', '>', ',', ';', '"', '(', ')', '\\']) < 0
        && MailAddress.TryCreate(email, out var parsed)
        && string.Equals(parsed.Address, email, StringComparison.Ordinal);
}
