namespace EnviroWatch.Environmental.Api.Domain;

public static class TimePrecision
{
    /// <summary>
    /// Đưa về UTC và cắt về micro giây. <c>timestamptz</c> của Postgres chỉ giữ micro giây còn
    /// <see cref="DateTimeOffset"/> có tick 100 ns; không cắt thì khóa trong in-memory store / test lệch với
    /// giá trị đọc lại từ DB. Npgsql cũng từ chối DateTimeOffset có offset khác 0 cho timestamptz.
    /// </summary>
    public static DateTimeOffset ToStorage(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
    }
}
