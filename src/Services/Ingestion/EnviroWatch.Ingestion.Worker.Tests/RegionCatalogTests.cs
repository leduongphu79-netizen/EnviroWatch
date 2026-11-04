using System.Globalization;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>
/// Bảo vệ <see cref="RegionCatalog"/> (nằm trong EnviroWatch.Contracts).
/// TODO: chuyển sang project EnviroWatch.Contracts.Tests nếu nhóm đồng ý — tạm đặt ở đây để
/// không phải tạo project mới.
/// </summary>
public class RegionCatalogTests
{
    private const string GuidPrefix = "b0000001-0000-4000-8000-";

    /// <summary>Bảng đông cứng: (số thứ tự, slug, Guid). Đổi bất kỳ dòng nào là phá dữ liệu đã lưu.</summary>
    private static readonly (int Number, string Slug, string Id)[] Frozen =
    [
        (1, "hanoi", "b0000001-0000-4000-8000-000000000001"),
        (2, "hcmc", "b0000001-0000-4000-8000-000000000002"),
        (3, "danang", "b0000001-0000-4000-8000-000000000003"),
        (4, "haiphong", "b0000001-0000-4000-8000-000000000004"),
        (5, "cantho", "b0000001-0000-4000-8000-000000000005"),
        (6, "hue", "b0000001-0000-4000-8000-000000000006"),
        (7, "nhatrang", "b0000001-0000-4000-8000-000000000007"),
        (8, "dalat", "b0000001-0000-4000-8000-000000000008"),
        (9, "halong", "b0000001-0000-4000-8000-000000000009"),
        (10, "vungtau", "b0000001-0000-4000-8000-000000000010"),
        (11, "quynhon", "b0000001-0000-4000-8000-000000000011"),
        (12, "bmt", "b0000001-0000-4000-8000-000000000012"),
        (13, "vinh", "b0000001-0000-4000-8000-000000000013"),
        (14, "bangkok", "b0000001-0000-4000-8000-000000000014"),
        (15, "jakarta", "b0000001-0000-4000-8000-000000000015"),
        (16, "manila", "b0000001-0000-4000-8000-000000000016"),
        (17, "kl", "b0000001-0000-4000-8000-000000000017"),
        (18, "sg", "b0000001-0000-4000-8000-000000000018"),
        (19, "pp", "b0000001-0000-4000-8000-000000000019"),
        (20, "yangon", "b0000001-0000-4000-8000-000000000020"),
        (21, "hk", "b0000001-0000-4000-8000-000000000021"),
        (22, "taipei", "b0000001-0000-4000-8000-000000000022"),
        (23, "tokyo", "b0000001-0000-4000-8000-000000000023"),
        (24, "seoul", "b0000001-0000-4000-8000-000000000024"),
        (25, "beijing", "b0000001-0000-4000-8000-000000000025"),
        (26, "delhi", "b0000001-0000-4000-8000-000000000026"),
        (27, "lahore", "b0000001-0000-4000-8000-000000000027"),
        (28, "dhaka", "b0000001-0000-4000-8000-000000000028"),
    ];

    [Fact]
    public void Catalog_has_28_regions()
    {
        Assert.Equal(28, RegionCatalog.All.Count);
    }

    [Fact]
    public void Ids_are_unique()
    {
        Assert.Equal(RegionCatalog.All.Count, RegionCatalog.All.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public void Slugs_are_unique()
    {
        Assert.Equal(RegionCatalog.All.Count,
            RegionCatalog.All.Select(r => r.Slug).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Ids_match_the_frozen_mapping_table()
    {
        Assert.Equal(Frozen.Length, RegionCatalog.All.Count);

        foreach (var (_, slug, id) in Frozen)
        {
            var region = RegionCatalog.FindBySlug(slug);
            Assert.NotNull(region);
            Assert.Equal(Guid.Parse(id), region.Id);
            Assert.Same(region, RegionCatalog.FindById(Guid.Parse(id)));
        }
    }

    /// <summary>Dashboard và map dùng slug trên URL (?region=hcmc) — danh sách và thứ tự đông cứng.</summary>
    [Fact]
    public void Slugs_match_the_frozen_list_in_prototype_order()
    {
        Assert.Equal(Frozen.Select(f => f.Slug), RegionCatalog.All.Select(r => r.Slug));
    }

    /// <summary>
    /// Mọi Guid theo sơ đồ b0000001-0000-4000-8000-0000000000NN với NN THẬP PHÂN, và số tăng dần
    /// theo thứ tự danh sách. Cho phép có khoảng trống (region bị bỏ thì số không được dùng lại).
    /// </summary>
    [Fact]
    public void Ids_follow_the_decimal_numbering_scheme_and_increase()
    {
        var previous = 0L;
        foreach (var region in RegionCatalog.All)
        {
            var text = region.Id.ToString("D");
            Assert.StartsWith(GuidPrefix, text, StringComparison.Ordinal);

            var suffix = text[GuidPrefix.Length..];
            Assert.Equal(12, suffix.Length);
            Assert.True(suffix.All(char.IsAsciiDigit),
                $"{region.Slug}: hậu tố '{suffix}' phải là số thập phân, không phải hex.");

            var number = long.Parse(suffix, CultureInfo.InvariantCulture);
            Assert.True(number > previous, $"{region.Slug}: số {number} phải lớn hơn số trước ({previous}).");
            previous = number;
        }
    }

    [Fact]
    public void Name_and_country_are_not_blank()
    {
        Assert.All(RegionCatalog.All, r =>
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Name), $"{r.Slug}: Name rỗng");
            Assert.False(string.IsNullOrWhiteSpace(r.Country), $"{r.Slug}: Country rỗng");
        });
    }

    [Fact]
    public void Coordinates_are_in_range()
    {
        Assert.All(RegionCatalog.All, r =>
        {
            Assert.InRange(r.Latitude, -90.0, 90.0);
            Assert.InRange(r.Longitude, -180.0, 180.0);
        });
    }

    [Fact]
    public void Lookups_return_null_or_throw_for_unknown_keys()
    {
        Assert.Null(RegionCatalog.FindById(Guid.Empty));
        Assert.Null(RegionCatalog.FindBySlug("atlantis"));
        Assert.Null(RegionCatalog.FindBySlug("HCMC")); // slug phân biệt hoa/thường
        Assert.Throws<KeyNotFoundException>(() => RegionCatalog.GetById(Guid.Empty));
    }

    [Fact]
    public void All_is_read_only()
    {
        var list = Assert.IsAssignableFrom<IList<Region>>(RegionCatalog.All);
        Assert.True(list.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => list[0] = list[1]);
    }
}
