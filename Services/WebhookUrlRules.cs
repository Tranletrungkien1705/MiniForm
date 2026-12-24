using System.Net;
using System.Net.Sockets;

namespace MiniForm.Services;

/// <summary>Webhook đẩy dữ liệu hồ sơ ra ngoài: chỉ nhận địa chỉ công khai, không cho trỏ vào mạng nội bộ của máy chủ.</summary>
public static class WebhookUrlRules
{
    /// <summary>Trả về lý do từ chối, hoặc null nếu địa chỉ dùng được.</summary>
    // shortcut: chỉ kiểm lúc lưu vì MiniForm chưa gửi webhook thật; khi làm bộ gửi phải kiểm lại IP lúc kết nối (DNS có thể đổi) và không đi theo chuyển hướng.
    public static async Task<string?> RejectReasonAsync(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return "Địa chỉ webhook phải bắt đầu bằng http:// hoặc https://.";
        var host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
        const string inside = "Địa chỉ webhook trỏ vào mạng nội bộ nên không được dùng. Hãy nhập địa chỉ công khai của hệ thống nhận.";
        if (IPAddress.TryParse(host, out var literal)) return IsPrivate(literal) ? inside : null;
        if (!host.Contains('.') || host.EndsWith(".localhost") || host.EndsWith(".local") || host.EndsWith(".internal")) return inside;
        try { return (await Dns.GetHostAddressesAsync(host)).Any(IsPrivate) ? inside : null; }
        catch (SocketException) { return null; } // tên miền chưa phân giải được thì chưa trỏ vào đâu
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.IPv6Any)) return true;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return (b[0] & 0xfe) == 0xfc || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast;
        return b[0] is 0 or 10 or 127 or >= 224 || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127);
    }
}
