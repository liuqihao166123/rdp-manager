using System.Net;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Core.Validation;

public static class EndpointFormatter
{
    public static string NormalizeHost(string host)
    {
        var value = host.Trim();
        if (value.StartsWith('[') && value.EndsWith(']'))
            value = value[1..^1];
        return value.TrimEnd('.').ToLowerInvariant();
    }

    public static string Format(string host, int port)
    {
        var normalized = NormalizeHost(host);
        var displayedHost = IPAddress.TryParse(normalized, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{normalized}]"
            : normalized;
        return port == 3389 ? displayedHost : $"{displayedHost}:{port}";
    }

    public static string CredentialTarget(RemoteProfile profile) => $"TERMSRV/{Format(profile.Host, profile.Port)}";

    public static (string Host, int Port) Parse(string endpoint)
    {
        var value = endpoint.Trim();
        if (value.StartsWith('['))
        {
            var closing = value.IndexOf(']');
            if (closing < 0) return (value, 3389);
            var host = value[1..closing];
            if (value.Length > closing + 2 && value[closing + 1] == ':' && int.TryParse(value[(closing + 2)..], out var ipv6Port))
            {
                if (ipv6Port is < 1 or > 65535)
                    throw new FormatException($"端口 {ipv6Port} 超出有效范围（1–65535）。");
                return (host, ipv6Port);
            }
            return (host, 3389);
        }

        var lastColon = value.LastIndexOf(':');
        // B4: 用首次与末次冒号位置比较判断是否只含一个冒号，避免 LINQ Count() 的额外分配
        if (lastColon > 0 && value.IndexOf(':') == lastColon && int.TryParse(value[(lastColon + 1)..], out var port))
        {
            if (port is < 1 or > 65535)
                throw new FormatException($"端口 {port} 超出有效范围（1–65535）。");
            return (value[..lastColon], port);
        }
        return (value, 3389);
    }
}
