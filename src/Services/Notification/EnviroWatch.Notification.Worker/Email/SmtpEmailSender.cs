using EnviroWatch.Notification.Worker.Domain;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Email;

/// <summary>
/// Gửi qua SMTP bằng MailKit: connect → (auth) → send → disconnect cho mỗi mail (lưu lượng thấp, đơn giản).
/// Không bật protocol logger của MailKit (nó in <c>RCPT TO:&lt;…&gt;</c> và có thể cả AUTH).
/// </summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private readonly SmtpOptions _options;
    private readonly RecipientDomainPolicy _recipients;

    public SmtpEmailSender(IOptions<SmtpOptions> options, IOptions<NotificationOptions> notification)
    {
        _options = options.Value;
        _recipients = RecipientDomainPolicy.Parse(notification.Value.Recipients.AllowedDomains);
    }

    public async Task SendAsync(OutgoingEmail email, CancellationToken ct)
    {
        var message = MimeMessageFactory.Create(email, _options, _recipients);

        try
        {
            using var client = new SmtpClient { Timeout = (int)_options.Timeout.TotalMilliseconds };
            await client.ConnectAsync(
                _options.Host,
                _options.Port,
                _options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None,
                ct);

            if (!string.IsNullOrEmpty(_options.Username))
            {
                await client.AuthenticateAsync(_options.Username, _options.Password, ct);
            }

            await client.SendAsync(message, ct);
            await client.DisconnectAsync(quit: true, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (SmtpCommandException ex) when (SmtpErrorClassifier.IsPermanent(ex))
        {
            throw new PermanentEmailException(SmtpErrorClassifier.Describe(ex), ex);
        }
        catch (Exception ex)
        {
            throw new TransientEmailException(SmtpErrorClassifier.Describe(ex), ex);
        }
    }
}
