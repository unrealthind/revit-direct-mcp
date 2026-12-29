using System;
using System.IO;
using System.Net;
using System.Globalization;
namespace RevitMcpBridge;

internal sealed record Endpoint(IPAddress Local, IPAddress Peer, int Port)
{
    internal static Endpoint Load()
    {
#if PRIVATE_TAILNET
        return LoadSettings(System.IO.Path.GetDirectoryName(typeof(Endpoint).Assembly.Location));
#else
        return new Endpoint(IPAddress.Loopback, IPAddress.Loopback, 56742);
#endif
    }
#if PRIVATE_TAILNET
    internal static Endpoint LoadSettings(string directory)
    {
        var bytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(directory, "revit-direct.settings"));
        return Parse(System.Text.Encoding.ASCII.GetString(bytes));
    }
#endif
    internal static Endpoint Parse(string text)
    {
        foreach (char c in text)
            if (!(c >= '0' && c <= '9') && ". \t\r\n".IndexOf(c) < 0)
                throw new FormatException("Use ASCII digits, dots, spaces and tabs without a BOM.");
        var parts = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || parts[0] == parts[1] || parts[2].StartsWith("0") ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port < 1024 || port > 65535)
            throw new FormatException("Expected two distinct tailnet IPv4 addresses and a port (1024-65535).");
        return new Endpoint(Tailnet(parts[0]), Tailnet(parts[1]), port);
    }
    private static IPAddress Tailnet(string raw)
    {
        if (IPAddress.TryParse(raw, out var ip) && ip.ToString() == raw) {
            var b = ip.GetAddressBytes();
            if (b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127) return ip;
        }
        throw new FormatException("Expected a canonical tailnet IPv4 address.");
    }
}
