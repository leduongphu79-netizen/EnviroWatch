namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Lỗi vĩnh viễn (ví dụ SMTP 550 người nhận không tồn tại): delivery → <c>rejected</c>, KHÔNG thử lại.</summary>
public sealed class PermanentEmailException : Exception
{
    public PermanentEmailException(string message, Exception? inner = null) : base(message, inner) { }
}
