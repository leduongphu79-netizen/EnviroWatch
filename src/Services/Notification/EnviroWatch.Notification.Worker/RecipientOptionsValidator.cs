using EnviroWatch.Notification.Worker.Domain;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker;

/// <summary>Tách khỏi <see cref="NotificationOptionsValidator"/> vì quy tắc <c>*</c> cần biết cả <c>Smtp:Host</c>.</summary>
public sealed class RecipientOptionsValidator : IValidateOptions<NotificationOptions>
{
    private readonly IOptions<SmtpOptions> _smtp;

    public RecipientOptionsValidator(IOptions<SmtpOptions> smtp)
    {
        _smtp = smtp;
    }

    public ValidateOptionsResult Validate(string? name, NotificationOptions options)
    {
        var errors = RecipientDomainPolicy.Validate(options.Recipients.AllowedDomains, _smtp.Value.Host);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
