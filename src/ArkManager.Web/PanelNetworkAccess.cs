using System.Net;

namespace ArkManager.Web;

public static class PanelNetworkAccess
{
    public static bool Allowed(bool allowRemoteHttps, bool allowLocalNetwork, bool isHttps,
        IPAddress? remoteAddress, string host)
    {
        if (remoteAddress is null) return false;
        remoteAddress = Normalize(remoteAddress);
        if (isHttps) return allowRemoteHttps || IsLoopback(remoteAddress);
        if (!IsLocalHost(host)) return false;
        return IsLoopback(remoteAddress) || allowLocalNetwork && IsLocalNetwork(remoteAddress);
    }

    public static bool IsLocalNetwork(IPAddress address)
    {
        address = Normalize(address);
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 10 ||
                bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
                bytes[0] == 192 && bytes[1] == 168 ||
                bytes[0] == 169 && bytes[1] == 254 ||
                bytes[0] == 100 && bytes[1] is >= 64 and <= 127;
        }
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || (address.GetAddressBytes()[0] & 0xfe) == 0xfc;
        return false;
    }

    private static bool IsLoopback(IPAddress address) => IPAddress.IsLoopback(Normalize(address));

    private static bool IsLocalHost(string host)
    {
        var name = host.TrimStart('[').TrimEnd(']');
        return string.Equals(name, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, Dns.GetHostName(), StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(name, out var address) && IsLocalNetwork(address);
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
