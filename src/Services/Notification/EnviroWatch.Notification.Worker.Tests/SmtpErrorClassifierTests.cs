using EnviroWatch.Notification.Worker.Email;
using MailKit.Net.Smtp;
using MimeKit;

namespace EnviroWatch.Notification.Worker.Tests;

public class SmtpErrorClassifierTests
{
    private static readonly MailboxAddress Alice = new("Alice", "alice@envirowatch.local");

    [Theory]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, true)]   // 550
    [InlineData(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, true)]      // 554
    [InlineData(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, false)]         // 450 — tạm thời
    [InlineData(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, false)]     // cấu hình From sai → sửa xong gửi được
    [InlineData(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, false)] // 421
    public void Only_5xx_for_recipient_or_message_is_permanent(SmtpErrorCode code, SmtpStatusCode status, bool permanent)
    {
        var ex = new SmtpCommandException(code, status, Alice, "rejected <alice@envirowatch.local>");

        Assert.Equal(permanent, SmtpErrorClassifier.IsPermanent(ex));
    }

    [Fact]
    public void Description_never_contains_the_full_address()
    {
        var ex = new SmtpCommandException(
            SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, Alice, "5.1.1 <alice@envirowatch.local> unknown user");

        var text = SmtpErrorClassifier.Describe(ex);

        Assert.StartsWith("SMTP 550 RecipientNotAccepted", text);
        Assert.DoesNotContain("alice@envirowatch.local", text);
        Assert.Contains("a***@envirowatch.local", text);
    }
}
