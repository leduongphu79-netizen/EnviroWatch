using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker;

public sealed class SmtpOptionsValidator : IValidateOptions<SmtpOptions>
{
    public ValidateOptionsResult Validate(string? name, SmtpOptions o)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(o.Host))
        {
            errors.Add("Smtp:Host bắt buộc.");
        }

        if (o.Port is < 1 or > 65535)
        {
            errors.Add("Smtp:Port phải trong 1..65535.");
        }

        if (!NotificationOptionsValidator.IsValidEmail(o.From))
        {
            errors.Add("Smtp:From không phải địa chỉ email hợp lệ.");
        }

        if (o.Timeout <= TimeSpan.Zero)
        {
            errors.Add("Smtp:Timeout phải > 0.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
