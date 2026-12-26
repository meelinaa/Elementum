using System.Net;
using System.Net.Sockets;

namespace Elementum.Api.Hosting;

/// <summary>
/// Decides which clients share a rate limit. For IPv4, it is every address. For IPv6, it is every /64 network, because
/// even a private internet connection has at least one. Otherwise, a client could get a new limit for every request
/// by using another one of its 18 quintillion addresses.
/// </summary>
public static class RateLimitKey
{
    private const int IPv6Bytes = 16;
    private const int IPv6NetworkBytes = 8;

    public static string For(IPAddress? address)
    {
        if (address is null)
            return "unknown";

        // The web server can report an IPv4 address as ::ffff:203.0.113.10. All of these are in the same /64 network.
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return address.ToString();

        Span<byte> network = stackalloc byte[IPv6Bytes];
        address.TryWriteBytes(network, out _);
        network[IPv6NetworkBytes..].Clear();
        return $"{new IPAddress(network)}/64";
    }
}
