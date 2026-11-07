namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// Làm sạch chuỗi lấy từ message trước khi đưa vào log: chính các message bị bỏ vì "rác" là message có thể chứa
/// CR/LF (giả dòng log) hoặc chuỗi rất dài.
/// </summary>
public static class LogText
{
    public const int MaxLength = 64;

    public static string Safe(string? value)
    {
        if (value is null)
        {
            return "(null)";
        }

        var cut = value.Length > MaxLength ? value[..MaxLength] + "…" : value;
        return string.Create(cut.Length, cut, static (span, src) =>
        {
            for (var i = 0; i < src.Length; i++)
            {
                span[i] = char.IsControl(src[i]) ? '?' : src[i];
            }
        });
    }
}
