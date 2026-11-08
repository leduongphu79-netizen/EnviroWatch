using System.Net;
using System.Net.Sockets;

namespace EnviroWatch.Gateway.RateLimiting;

/// <summary>
/// IP → khóa phân vùng và IP → dạng đã che cho log (design §4.2, §6.4). Chỉ dùng <c>Connection.RemoteIpAddress</c>: header <c>X-Forwarded-For</c>
/// của client không bao giờ được đọc ở đây (chỉ middleware ForwardedHeaders, và chỉ khi có <c>KnownProxies</c>, mới đổi được giá trị này).
/// </summary>
public static class ClientNetwork
{
    public const string Unknown = "unknown";

    /// <summary>
    /// IPv4 theo /32; IPv6 gộp theo /64 — một máy thường được cấp cả /64 và đổi địa chỉ trong đó tùy ý, nên phân vùng theo /128 cho phép né
    /// hạn mức và làm phình bảng phân vùng. IPv4-mapped-IPv6 chuẩn hóa về IPv4.
    /// </summary>
    public static string PartitionKey(IPAddress? address)
    {
        if (address is null)
        {
            return Unknown;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return "v4:" + address;
        }

        var bytes = address.GetAddressBytes();
        return "v6:" + Convert.ToHexStringLower(bytes, 0, 8) + "/64";
    }

    /// <summary>IP đã che cho log: IPv4 giữ /24 (<c>203.0.113.x</c>), IPv6 giữ /48. Đủ thấy nguồn tấn công, không lưu IP đầy đủ (dữ liệu cá nhân).</summary>
    public static string Masked(IPAddress? address)
    {
        if (address is null)
        {
            return Unknown;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.x";
        }

        var prefix = new byte[16];
        Array.Copy(bytes, prefix, 6);
        return new IPAddress(prefix) + "/48";
    }
}
