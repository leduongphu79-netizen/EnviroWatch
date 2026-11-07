using System.Text.RegularExpressions;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Identity.Api.Domain.Subscriptions;

/// <summary>
/// <c>{region}</c> trên URL: slug chữ thường hoặc Guid dạng <c>D</c>, cùng quy ước với Environmental để Vue dùng chung một
/// cách gọi. Hình dạng sai → <see cref="IdentityError.InvalidRegion"/> (400); đúng hình dạng nhưng không có trong
/// <see cref="RegionCatalog"/> → <see cref="IdentityError.RegionNotFound"/> (404).
/// </summary>
public static partial class RegionResolver
{
    public static (IdentityError Error, Region? Region) Resolve(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return (IdentityError.InvalidRegion, null);
        }

        if (raw.Length == 36 && raw[8] == '-' && raw[13] == '-' && raw[18] == '-' && raw[23] == '-')
        {
            if (!Guid.TryParseExact(raw, "D", out var id))
            {
                return (IdentityError.InvalidRegion, null);
            }

            var byId = RegionCatalog.FindById(id);
            return byId is null ? (IdentityError.RegionNotFound, null) : (IdentityError.None, byId);
        }

        if (!SlugPattern().IsMatch(raw))
        {
            return (IdentityError.InvalidRegion, null);
        }

        var bySlug = RegionCatalog.FindBySlug(raw);
        return bySlug is null ? (IdentityError.RegionNotFound, null) : (IdentityError.None, bySlug);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
