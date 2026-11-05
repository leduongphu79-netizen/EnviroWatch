using EnviroWatch.Notification.Worker.Domain;
using MailKit.Net.Smtp;

namespace EnviroWatch.Notification.Worker.Email;

/// <summary>
/// Phân loại lỗi SMTP. Vĩnh viễn (không retry) CHỈ KHI server trả mã 5xx cho người nhận hoặc cho nội dung
/// thư — lỗi đó lặp lại y hệt nếu gửi lại. Mọi lỗi khác (socket, timeout, 4xx, lỗi giao thức, 5xx của
/// sender/AUTH — tức là lỗi cấu hình phía mình, sửa xong thì gửi được) là tạm thời.
/// </summary>
public static class SmtpErrorClassifier
{
    public static bool IsPermanent(SmtpCommandException ex) =>
        (int)ex.StatusCode >= 500
        && ex.ErrorCode is SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted;

    /// <summary>Mô tả ngắn, đã che mọi địa chỉ email (server hay lặp lại địa chỉ trong message lỗi).</summary>
    public static string Describe(Exception ex)
    {
        var text = ex switch
        {
            SmtpCommandException cmd => $"SMTP {(int)cmd.StatusCode} {cmd.ErrorCode}: {cmd.Message}",
            SmtpProtocolException proto => $"SMTP protocol error: {proto.Message}",
            _ => $"{ex.GetType().Name}: {ex.Message}",
        };

        return TextSanitizer.Clean(EmailMask.Redact(text), 500);
    }
}
