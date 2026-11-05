namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Lỗi tạm thời (kết nối, timeout, 4xx): delivery → <c>failed</c>, được thử lại.</summary>
public sealed class TransientEmailException : Exception
{
    public TransientEmailException(string message, Exception? inner = null) : base(message, inner) { }
}
