namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Gửi một email. Implementation phải ném <see cref="PermanentEmailException"/> cho lỗi vĩnh viễn
/// (không retry) và <see cref="TransientEmailException"/> (hoặc bất kỳ exception nào khác) cho lỗi tạm thời.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(OutgoingEmail email, CancellationToken ct);
}
