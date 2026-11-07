using System.Text.RegularExpressions;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// Giải mã <c>{region}</c> trên URL: slug (Vue dùng trên URL) hoặc Guid (log và các service khác dùng) — design §4.1.
/// </summary>
public static partial class RegionResolver
{
    public static (LookupStatus Status, Region? Region) Resolve(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return (LookupStatus.Invalid, null);
        }

        // Chuỗi có hình dạng Guid mà parse lỗi là lỗi định dạng (400), không phải "slug không tồn tại" (404) —
        // để client nhận ra mình gõ sai Guid.
        if (LooksLikeGuid(raw))
        {
            if (!Guid.TryParseExact(raw, "D", out var id))
            {
                return (LookupStatus.Invalid, null);
            }

            var byId = RegionCatalog.FindById(id);
            return byId is null ? (LookupStatus.NotFound, null) : (LookupStatus.Found, byId);
        }

        if (!SlugPattern().IsMatch(raw))
        {
            return (LookupStatus.Invalid, null);
        }

        // Phân biệt hoa/thường như RegionCatalog: "HANOI" đã bị loại ở regex (400).
        var bySlug = RegionCatalog.FindBySlug(raw);
        return bySlug is null ? (LookupStatus.NotFound, null) : (LookupStatus.Found, bySlug);
    }

    private static bool LooksLikeGuid(string s) =>
        s.Length == 36 && s[8] == '-' && s[13] == '-' && s[18] == '-' && s[23] == '-';

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
