using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace EnviroWatch.Contracts.Regions;

/// <summary>
/// NGUỒN DUY NHẤT danh mục region (28 thành phố, port từ <c>prototype/src/regions.js</c>).
/// </summary>
/// <remarks>
/// <para><b>QUY TẮC ĐÔNG CỨNG cho Guid</b> — sơ đồ <c>b0000001-0000-4000-8000-0000000000NN</c>:</para>
/// <list type="bullet">
///   <item>NN là số thứ tự <b>thập phân</b> viết thẳng vào 12 chữ số cuối, KHÔNG đổi sang hex
///   (region số 28 là <c>...000000000028</c>, không phải <c>...00000000001c</c>).</item>
///   <item>Số 01..28 theo đúng thứ tự trong <c>prototype/src/regions.js</c>.</item>
///   <item><b>Không bao giờ</b> đánh số lại và <b>không bao giờ</b> dùng lại một số đã cấp — kể cả
///   khi region bị bỏ. Region mới luôn lấy số kế tiếp (29, 30, ...).</item>
///   <item>Slug cũng đông cứng: dashboard/map dùng slug trên URL (<c>?region=hcmc</c>).</item>
/// </list>
/// <para>Thêm hoặc sửa region là <b>thay đổi Contracts</b> — mọi service rebuild, và Guid đã nằm
/// trong dữ liệu của Alert/Environmental/Notification/Identity. Phải báo cả nhóm trước khi sửa.</para>
/// <para>Bảng được bảo vệ bởi <c>RegionCatalogTests</c> (hiện đặt trong
/// <c>EnviroWatch.Ingestion.Worker.Tests</c>).</para>
/// <para>TODO: proposal có chức năng admin quản lý region → về lâu dài nguồn gốc sẽ là DB
/// (seed từ catalog này), Guid giữ nguyên.</para>
/// </remarks>
public static class RegionCatalog
{
    private static readonly Region[] Regions =
    [
        // ---- Vietnam ----
        new(Guid.Parse("b0000001-0000-4000-8000-000000000001"), "hanoi",    "Hanoi",            "Vietnam",     21.0285, 105.8542),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000002"), "hcmc",     "Ho Chi Minh City", "Vietnam",     10.8231, 106.6297),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000003"), "danang",   "Da Nang",          "Vietnam",     16.0544, 108.2022),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000004"), "haiphong", "Hai Phong",        "Vietnam",     20.8449, 106.6881),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000005"), "cantho",   "Can Tho",          "Vietnam",     10.0452, 105.7469),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000006"), "hue",      "Hue",              "Vietnam",     16.4637, 107.5909),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000007"), "nhatrang", "Nha Trang",        "Vietnam",     12.2388, 109.1967),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000008"), "dalat",    "Da Lat",           "Vietnam",     11.9404, 108.4583),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000009"), "halong",   "Ha Long",          "Vietnam",     20.9510, 107.0787),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000010"), "vungtau",  "Vung Tau",         "Vietnam",     10.3460, 107.0843),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000011"), "quynhon",  "Quy Nhon",         "Vietnam",     13.7829, 109.2196),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000012"), "bmt",      "Buon Ma Thuot",    "Vietnam",     12.6667, 108.0500),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000013"), "vinh",     "Vinh",             "Vietnam",     18.6792, 105.6811),

        // ---- Southeast Asia + nearby ----
        new(Guid.Parse("b0000001-0000-4000-8000-000000000014"), "bangkok",  "Bangkok",          "Thailand",    13.7563, 100.5018),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000015"), "jakarta",  "Jakarta",          "Indonesia",   -6.2088, 106.8456),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000016"), "manila",   "Manila",           "Philippines", 14.5995, 120.9842),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000017"), "kl",       "Kuala Lumpur",     "Malaysia",     3.1390, 101.6869),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000018"), "sg",       "Singapore",        "Singapore",    1.3521, 103.8198),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000019"), "pp",       "Phnom Penh",       "Cambodia",    11.5564, 104.9282),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000020"), "yangon",   "Yangon",           "Myanmar",     16.8661,  96.1951),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000021"), "hk",       "Hong Kong",        "China",       22.3193, 114.1694),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000022"), "taipei",   "Taipei",           "Taiwan",      25.0330, 121.5654),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000023"), "tokyo",    "Tokyo",            "Japan",       35.6762, 139.6503),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000024"), "seoul",    "Seoul",            "South Korea", 37.5665, 126.9780),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000025"), "beijing",  "Beijing",          "China",       39.9042, 116.4074),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000026"), "delhi",    "Delhi",            "India",       28.7041,  77.1025),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000027"), "lahore",   "Lahore",           "Pakistan",    31.5204,  74.3587),
        new(Guid.Parse("b0000001-0000-4000-8000-000000000028"), "dhaka",    "Dhaka",            "Bangladesh",  23.8103,  90.4125),
        // Region mới: số kế tiếp là 29. KHÔNG dùng lại số cũ.
    ];

    private static readonly FrozenDictionary<Guid, Region> ById =
        Regions.ToFrozenDictionary(r => r.Id);

    private static readonly FrozenDictionary<string, Region> BySlug =
        Regions.ToFrozenDictionary(r => r.Slug, StringComparer.Ordinal);

    /// <summary>Tất cả region, đúng thứ tự prototype. Chỉ đọc (không cast ngược về mảng được).</summary>
    public static IReadOnlyList<Region> All { get; } = new ReadOnlyCollection<Region>(Regions);

    public static Region? FindById(Guid id) => ById.GetValueOrDefault(id);

    /// <summary>Tra theo slug, phân biệt hoa/thường (slug chuẩn luôn viết thường).</summary>
    public static Region? FindBySlug(string slug) => BySlug.GetValueOrDefault(slug);

    /// <summary>Như <see cref="FindById"/> nhưng ném nếu không có.</summary>
    public static Region GetById(Guid id) =>
        FindById(id) ?? throw new KeyNotFoundException($"RegionId '{id}' không có trong RegionCatalog.");
}
