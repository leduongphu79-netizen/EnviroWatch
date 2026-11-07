using System.Text.Json;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// Đọc thân JSON có giới hạn 16 KB. Tự đọc thay vì để minimal API bind: lỗi bind mặc định trả 400 với body không theo ProblemDetails
/// của dự án (design §2.1). Trường thừa (kể cả <c>role</c>) bị BỎ QUA — mặc định của System.Text.Json (design §7.3).
/// </summary>
public static class JsonBody
{
    public const int MaxBytes = 16 * 1024;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary><c>null</c> = thân rỗng, quá lớn, không phải JSON, sai kiểu, hoặc là <c>null</c>.</summary>
    public static async Task<T?> ReadAsync<T>(HttpRequest request, CancellationToken ct) where T : class
    {
        if (request.ContentLength is > MaxBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
