using System.Net;
using System.Net.Sockets;

namespace Pena_e_Arte.Domain.Services;

/// <summary>PB3: what is kept about a signed-in device: a readable label and a coarse network prefix.</summary>
public static class SessionDevice
{
    public const int MaxLabelLength = 64;
    public const string Unknown = "Unknown device";

    /// <summary>"Chrome on Windows", "Safari", "Android", or "Unknown device".</summary>
    public static string Label(string? browser, string? os)
    {
        string b = browser?.Trim() ?? string.Empty;
        string o = os?.Trim() ?? string.Empty;
        string label = (b.Length > 0, o.Length > 0) switch
        {
            (true, true) => $"{b} on {o}",
            (true, false) => b,
            (false, true) => o,
            _ => Unknown,
        };
        return label.Length <= MaxLabelLength ? label : label[..MaxLabelLength];
    }

    /// <summary>
    /// The first two octets of an IPv4 address ("203.0") or the first three groups of an IPv6 one
    /// ("2001:db8:85a3"). Enough to tell "the same network as usual" from "somewhere else", not enough to be the
    /// address. An IPv4 address carried inside IPv6 is treated as IPv4.
    /// </summary>
    public static string? IpPrefix(IPAddress? address)
    {
        if (address is null) return null;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] bytes = address.GetAddressBytes();
            return $"{bytes[0]}.{bytes[1]}";
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] bytes = address.GetAddressBytes();
            return string.Join(':', Enumerable.Range(0, 3).Select(i => ((bytes[2 * i] << 8) | bytes[2 * i + 1]).ToString("x")));
        }

        return null;
    }
}
