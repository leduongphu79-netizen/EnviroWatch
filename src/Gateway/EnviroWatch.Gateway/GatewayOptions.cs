using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway;

/// <summary>Cấu hình <c>Gateway:*</c> (design §4–§8, quyết định §14). Không có giá trị bí mật nào ở Tầng 1.</summary>
public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    public CorsSettings Cors { get; set; } = new();

    public RateLimitSettings RateLimiting { get; set; } = new();

    public ForwardedHeaderSettings ForwardedHeaders { get; set; } = new();

    /// <summary>Identity tự giới hạn 16 KB; Environmental chỉ có GET. Mặc định Kestrel 30 MB là quá rộng cho một cổng công khai.</summary>
    public long MaxRequestBodyBytes { get; set; } = 32 * 1024;

    public IntrospectionSettings Introspection { get; set; } = new();
}

public sealed class CorsSettings
{
    /// <summary>Production mặc định RỖNG = không origin nào. Dev (Vite): <c>http://localhost:5173</c>.</summary>
    public string[] AllowedOrigins { get; set; } = [];

    public TimeSpan PreflightMaxAge { get; set; } = TimeSpan.FromMinutes(10);
}

/// <summary>Số request cho phép trong một <see cref="Window"/> (cửa sổ trượt). Con số mặc định theo quyết định câu 7.</summary>
public sealed class RateLimitSettings
{
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);

    public int SegmentsPerWindow { get; set; } = 6;

    /// <summary>L1, theo IP, MỌI request, chạy trước mọi việc tốn kém. Phải lớn hơn mọi hạn mức khác (kiểm lúc khởi động).</summary>
    public int Flood { get; set; } = 1500;

    /// <summary>L2, theo IP: số lần cache introspect TRƯỢT (tức số lần gọi Identity) — Tầng 2.</summary>
    public int Introspect { get; set; } = 20;

    public int AuthStrict { get; set; } = 20;

    public int AuthToken { get; set; } = 30;

    public int DataAnonymous { get; set; } = 240;

    public int DataUser { get; set; } = 600;

    public int DataDeveloper { get; set; } = 1200;

    public int Account { get; set; } = 120;

    /// <summary>Trần số phân vùng IP. Vượt trần: IP mới dùng chung phân vùng "tràn" (design §4.2).</summary>
    public int MaxPartitions { get; set; } = 100_000;

    public int OverflowPermitLimit { get; set; } = 600;
}

/// <summary>Rỗng (mặc định) = KHÔNG tin header <c>X-Forwarded-For</c> nào (design §4.3).</summary>
public sealed class ForwardedHeaderSettings
{
    public string[] KnownProxies { get; set; } = [];

    /// <summary>CIDR, ví dụ <c>10.0.0.0/8</c>.</summary>
    public string[] KnownNetworks { get; set; } = [];

    public bool Enabled => KnownProxies.Length > 0 || KnownNetworks.Length > 0;
}

/// <summary>Tầng 2 (design §8–§9). <see cref="InternalKey"/> RỖNG = Tầng 2 tắt: request có <c>X-Api-Key</c> nhận 503.</summary>
public sealed class IntrospectionSettings
{
    /// <summary>BÍ MẬT, chỉ từ biến môi trường <c>Gateway__Introspection__InternalKey</c> (compose: <c>INTERNAL_API_KEY</c>).</summary>
    public string InternalKey { get; set; } = string.Empty;

    public bool Enabled => !string.IsNullOrWhiteSpace(InternalKey);

    /// <summary>Địa chỉ NỘI BỘ của Identity (mạng compose), kết thúc bằng <c>/</c>.</summary>
    public string IdentityAddress { get; set; } = "http://identity-api:8080/";

    /// <summary>Quá hạn → 503 fail-closed (design §9).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>= độ trễ thu hồi tối đa của API key ở Gateway.</summary>
    public TimeSpan PositiveTtl { get; set; } = TimeSpan.FromSeconds(60);

    public TimeSpan NegativeTtl { get; set; } = TimeSpan.FromSeconds(10);

    public int CacheMaxEntries { get; set; } = 10_000;

    /// <summary>Số lời gọi Identity cùng lúc (toàn Gateway) và số chờ; quá → 503 (bảo vệ Identity khi nhiều IP cùng lúc, §8.5).</summary>
    public int MaxConcurrent { get; set; } = 8;

    public int QueueLimit { get; set; } = 32;
}

public sealed class GatewayOptionsValidator : IValidateOptions<GatewayOptions>
{
    private readonly IConfiguration? _configuration;

    public GatewayOptionsValidator(IConfiguration? configuration = null)
    {
        _configuration = configuration;
    }

    public ValidateOptionsResult Validate(string? name, GatewayOptions o)
    {
        var errors = new List<string>();
        ValidateCors(o.Cors, errors);
        ValidateRateLimits(o.RateLimiting, errors);
        ValidateForwardedHeaders(o.ForwardedHeaders, errors);
        ValidateIntrospection(o.Introspection, _configuration?["Jwt:SigningKey"], errors);

        if (o.MaxRequestBodyBytes is < 1024 or > 1024 * 1024)
        {
            errors.Add("Gateway:MaxRequestBodyBytes phải trong khoảng 1024..1048576.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    /// <summary>Origin phải là <c>http(s)://host[:port]</c> chính xác: không <c>*</c>, không đường dẫn, không dấu <c>/</c> cuối.</summary>
    public static bool IsValidOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin) || origin.Contains('*') || origin != origin.Trim() || origin.EndsWith('/'))
        {
            return false;
        }

        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
               && string.IsNullOrEmpty(uri.UserInfo)
               && uri.AbsolutePath == "/"
               && string.IsNullOrEmpty(uri.Query)
               && string.IsNullOrEmpty(uri.Fragment)
               && string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateCors(CorsSettings cors, List<string> errors)
    {
        // Không nêu giá trị origin (cấu hình không bí mật, nhưng giữ một quy ước: lỗi khởi động chỉ nêu tên khóa + lý do).
        for (var i = 0; i < cors.AllowedOrigins.Length; i++)
        {
            if (!IsValidOrigin(cors.AllowedOrigins[i]))
            {
                errors.Add($"Gateway:Cors:AllowedOrigins:{i} phải là origin chính xác dạng http(s)://host[:port] (không '*', không đường dẫn, không '/' cuối).");
            }
        }

        if (cors.PreflightMaxAge < TimeSpan.Zero || cors.PreflightMaxAge > TimeSpan.FromHours(2))
        {
            errors.Add("Gateway:Cors:PreflightMaxAge phải trong khoảng 00:00:00..02:00:00.");
        }
    }

    private static void ValidateRateLimits(RateLimitSettings r, List<string> errors)
    {
        if (r.Window < TimeSpan.FromSeconds(1) || r.Window > TimeSpan.FromHours(1))
        {
            errors.Add("Gateway:RateLimiting:Window phải trong khoảng 00:00:01..01:00:00.");
        }

        if (r.SegmentsPerWindow is < 1 or > 60)
        {
            errors.Add("Gateway:RateLimiting:SegmentsPerWindow phải trong khoảng 1..60.");
        }

        var limits = new (string Name, int Value)[]
        {
            (nameof(r.Flood), r.Flood), (nameof(r.Introspect), r.Introspect), (nameof(r.AuthStrict), r.AuthStrict),
            (nameof(r.AuthToken), r.AuthToken), (nameof(r.DataAnonymous), r.DataAnonymous), (nameof(r.DataUser), r.DataUser),
            (nameof(r.DataDeveloper), r.DataDeveloper), (nameof(r.Account), r.Account), (nameof(r.OverflowPermitLimit), r.OverflowPermitLimit),
        };
        foreach (var (limitName, value) in limits)
        {
            if (value is < 1 or > 1_000_000)
            {
                errors.Add($"Gateway:RateLimiting:{limitName} phải trong khoảng 1..1000000.");
            }
        }

        // Quyết định câu 7: flood (theo IP) phải CAO HƠN mọi hạn mức khác, nếu không developer gọi từ một IP sẽ bị L1 chặn trước khi
        // dùng hết hạn mức của mình, và hạn mức theo route trở thành vô nghĩa.
        var highest = limits.Where(l => l.Name is not nameof(r.Flood) and not nameof(r.OverflowPermitLimit)).Max(l => l.Value);
        if (r.Flood <= highest)
        {
            errors.Add("Gateway:RateLimiting:Flood phải lớn hơn mọi hạn mức khác (kể cả DataDeveloper).");
        }

        if (r.MaxPartitions is < 1 or > 10_000_000)
        {
            errors.Add("Gateway:RateLimiting:MaxPartitions phải trong khoảng 1..10000000.");
        }
    }

    /// <summary>
    /// Khóa nội bộ: rỗng = Tầng 2 tắt (hợp lệ). Đặt thì cùng quy tắc với khóa JWT, và KHÔNG được trùng khóa JWT (quyết định câu 19): một bí mật
    /// không dùng cho hai việc. Message chỉ nêu tên + lý do.
    /// </summary>
    private static void ValidateIntrospection(IntrospectionSettings i, string? jwtKey, List<string> errors)
    {
        const string Name = "Gateway:Introspection:InternalKey (biến môi trường INTERNAL_API_KEY → Gateway__Introspection__InternalKey)";
        if (i.Enabled)
        {
            if (Security.JwtSigningKeyRules.Check(i.InternalKey) is { } reason)
            {
                errors.Add($"{Name} không dùng được: {reason}. Sinh khóa: openssl rand -base64 32");
            }
            else if (Security.JwtSigningKeyRules.Check(jwtKey) is null
                     && Security.JwtSigningKeyRules.Decode(jwtKey!).AsSpan().SequenceEqual(Security.JwtSigningKeyRules.Decode(i.InternalKey)))
            {
                errors.Add($"{Name} không được trùng khóa ký JWT (JWT_SIGNING_KEY).");
            }
        }

        if (!Uri.TryCreate(i.IdentityAddress, UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) || !i.IdentityAddress.EndsWith('/'))
        {
            errors.Add("Gateway:Introspection:IdentityAddress phải là URL http(s) tuyệt đối kết thúc bằng '/'.");
        }

        if (i.Timeout < TimeSpan.FromMilliseconds(100) || i.Timeout > TimeSpan.FromSeconds(30))
        {
            errors.Add("Gateway:Introspection:Timeout phải trong khoảng 00:00:00.1..00:00:30.");
        }

        if (i.PositiveTtl < TimeSpan.FromSeconds(1) || i.PositiveTtl > TimeSpan.FromMinutes(10))
        {
            errors.Add("Gateway:Introspection:PositiveTtl phải trong khoảng 00:00:01..00:10:00 (đó là độ trễ thu hồi API key).");
        }

        if (i.NegativeTtl < TimeSpan.FromSeconds(1) || i.NegativeTtl > i.PositiveTtl)
        {
            errors.Add("Gateway:Introspection:NegativeTtl phải trong khoảng 00:00:01..PositiveTtl.");
        }

        if (i.CacheMaxEntries is < 100 or > 1_000_000)
        {
            errors.Add("Gateway:Introspection:CacheMaxEntries phải trong khoảng 100..1000000.");
        }

        if (i.MaxConcurrent is < 1 or > 256 || i.QueueLimit is < 0 or > 10_000)
        {
            errors.Add("Gateway:Introspection:MaxConcurrent phải trong khoảng 1..256 và QueueLimit 0..10000.");
        }
    }

    private static void ValidateForwardedHeaders(ForwardedHeaderSettings f, List<string> errors)
    {
        for (var i = 0; i < f.KnownProxies.Length; i++)
        {
            if (!IPAddress.TryParse(f.KnownProxies[i], out _))
            {
                errors.Add($"Gateway:ForwardedHeaders:KnownProxies:{i} không phải địa chỉ IP.");
            }
        }

        for (var i = 0; i < f.KnownNetworks.Length; i++)
        {
            if (!IPNetwork.TryParse(f.KnownNetworks[i], out _))
            {
                errors.Add($"Gateway:ForwardedHeaders:KnownNetworks:{i} không phải CIDR (ví dụ 10.0.0.0/8).");
            }
        }
    }
}
