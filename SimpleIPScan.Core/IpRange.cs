using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;

namespace SimpleIPScan.Core;

/// <summary>An inclusive range of IPv4 addresses.</summary>
public sealed class IpRange
{
    /// <summary>The largest range that can be scanned: a full /16 network.</summary>
    public const int MaxAddresses = 65_536;

    private readonly uint _start;

    private IpRange(uint start, uint end)
    {
        _start = start;
        Count = (int)(end - start + 1);
        Start = FromUInt32(start);
        End = FromUInt32(end);
    }

    public IPAddress Start { get; }
    public IPAddress End { get; }
    public int Count { get; }

    public IEnumerable<IPAddress> Addresses()
    {
        for (var offset = 0; offset < Count; offset++)
        {
            yield return FromUInt32(_start + (uint)offset);
        }
    }

    public bool Contains(IPAddress address)
    {
        var value = ToUInt32(address);
        return value >= _start && value - _start < (uint)Count;
    }

    public static bool TryCreate(
        string? start,
        string? end,
        [NotNullWhen(true)] out IpRange? range,
        [NotNullWhen(false)] out string? error)
    {
        range = null;

        if (!TryParseAddress(start, out var first))
        {
            error = "The start address is not valid. Enter four numbers from 0 to 255, such as 192.168.1.1.";
            return false;
        }

        if (!TryParseAddress(end, out var last))
        {
            error = "The end address is not valid. Enter four numbers from 0 to 255, such as 192.168.1.254.";
            return false;
        }

        if (last < first)
        {
            error = "The end address must not be lower than the start address.";
            return false;
        }

        if ((long)last - first + 1 > MaxAddresses)
        {
            error = $"That range is too large. The limit is {MaxAddresses:N0} addresses per scan.";
            return false;
        }

        range = new IpRange(first, last);
        error = null;
        return true;
    }

    // IPAddress.Parse is not used here: it accepts shorthand such as "10.1" and
    // reads numbers with leading zeros ("192.168.001.010") as octal.
    private static bool TryParseAddress(string? text, out uint value)
    {
        value = 0;
        var parts = (text ?? "").Trim().Split('.');
        if (parts.Length != 4)
        {
            return false;
        }

        foreach (var part in parts)
        {
            if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var octet))
            {
                return false;
            }

            value = (value << 8) | octet;
        }

        return true;
    }

    internal static uint ToUInt32(IPAddress address) =>
        BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    internal static IPAddress FromUInt32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return new IPAddress(bytes);
    }
}
