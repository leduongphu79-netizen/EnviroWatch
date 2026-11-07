namespace EnviroWatch.Identity.Api.Domain;

/// <summary>Kết quả của một thao tác Domain: có giá trị, hoặc có lỗi (kèm <see cref="RetryAfter"/> cho lỗi 429).</summary>
public readonly record struct Result<T>(T? Value, IdentityError Error, TimeSpan? RetryAfter = null)
    where T : class
{
    public bool Ok => Error == IdentityError.None;

    public static Result<T> Success(T value) => new(value, IdentityError.None);

    public static Result<T> Fail(IdentityError error, TimeSpan? retryAfter = null) => new(null, error, retryAfter);

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(IdentityError error) => Fail(error);
}
