using System.Net;
using System.Net.Sockets;

namespace QueenZone.Web;

/// <summary>Normalizes client addresses for process-local forum IP counters. IPs never leave memory.</summary>
internal static class ForumClientIp
{
    public static IPAddress Normalize(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            return ip.MapToIPv4();
        }

        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return ip;
        }

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes);
    }
}
