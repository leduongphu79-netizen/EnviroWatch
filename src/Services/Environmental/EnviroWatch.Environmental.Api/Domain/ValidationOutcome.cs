namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Kết quả validate: hoặc có <see cref="Measurement"/>, hoặc có <see cref="Reason"/>.</summary>
/// <param name="UnitMismatch">Đơn vị khác đơn vị chuẩn — vẫn lưu, chỉ log Warning (design §2.3).</param>
public sealed record ValidationOutcome(Measurement? Measurement, RejectionReason? Reason, bool UnitMismatch)
{
    public bool Accepted => Measurement is not null;

    public static ValidationOutcome Accept(Measurement m, bool unitMismatch) => new(m, null, unitMismatch);

    public static ValidationOutcome Reject(RejectionReason reason) => new(null, reason, false);
}
