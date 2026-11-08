using EnviroWatch.Notification.Worker.Domain;
using MimeKit;

namespace EnviroWatch.Notification.Worker.Email;

/// <summary>
/// Dựng <see cref="MimeMessage"/> (multipart/alternative: text + HTML) từ <see cref="OutgoingEmail"/>.
/// Tách khỏi <see cref="SmtpEmailSender"/> để test được MIME thật mà không cần SMTP (<c>MimeSafetyTests</c>).
/// </summary>
public static class MimeMessageFactory
{
    public const string AlertHeader = "X-EnviroWatch-Alert";
    public const string MessageIdDomain = "envirowatch.local";

    /// <exception cref="PermanentEmailException">Địa chỉ không hợp lệ hoặc domain không được phép (gửi lại cũng vô ích).</exception>
    public static MimeMessage Create(OutgoingEmail email, SmtpOptions smtp, RecipientDomainPolicy recipients)
    {
        // MimeKit ≤ 4.15.0 (GHSA-g7hc-96xr-gvvx) chấp nhận CR/LF trong quoted local-part ("a\r\nRCPT TO:<x>"@d)
        // và SmtpClient ghi nguyên vào lệnh RCPT TO → chèn lệnh SMTP. Chặn ở đây bất kể địa chỉ đến từ seed hay
        // (Phase 2) từ Identity: chỉ nhận dạng addr-spec đơn giản, không ngoặc kép, không ký tự điều khiển.
        if (!NotificationOptionsValidator.IsValidEmail(email.To))
        {
            throw new PermanentEmailException("invalid recipient address");
        }

        // Đặt ở đây chứ không ở lúc chọn người nhận: consumer và sweeper đều đi qua cửa này, nên mail đã lên lịch từ trước cũng bị chặn.
        if (!recipients.IsAllowed(email.To))
        {
            throw new PermanentEmailException("recipient domain not allowed");
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(TextSanitizer.Clean(smtp.FromName, 100), smtp.From));
        message.To.Add(new MailboxAddress(TextSanitizer.Clean(email.ToName, EmailRenderer.MaxNameLength), email.To));

        // Lớp chặn thứ ba (sau whitelist + sanitizer ở renderer); MimeKit còn tự encode header RFC 2047.
        message.Subject = TextSanitizer.Clean(email.Subject, EmailRenderer.MaxSubjectLength);
        message.MessageId = $"{email.DeliveryId:N}@{MessageIdDomain}";
        message.Headers.Add(AlertHeader, TextSanitizer.Clean(email.AlertTag, 120));

        var body = new BodyBuilder
        {
            TextBody = email.TextBody,
            HtmlBody = email.HtmlBody,
        };
        message.Body = body.ToMessageBody();
        return message;
    }
}
