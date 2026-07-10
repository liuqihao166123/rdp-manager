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
                return (host, ipv6Port);
            return (host, 3389);
        }

        var lastColon = value.LastIndexOf(':');
        if (lastColon > 0 && value.Count(c => c == ':') == 1 && int.TryParse(value[(lastColon + 1)..], out var port))
            return (value[..lastColon], port);
        return (value, 3389);
    }
}
