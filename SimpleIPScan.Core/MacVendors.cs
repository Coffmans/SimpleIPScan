using System.IO.Compression;
using System.Net.NetworkInformation;

namespace SimpleIPScan.Core;

/// <summary>Finds a device's manufacturer from its MAC address, using a bundled copy of the IEEE registry.</summary>
public static class MacVendors
{
    public const string PrivateAddress = "Randomized or virtual address";

    private static readonly Lazy<Dictionary<string, string>> Vendors = new(Load);

    public static string? Find(PhysicalAddress mac)
    {
        var bytes = mac.GetAddressBytes();
        if (bytes.Length != 6)
        {
            return null;
        }

        // Addresses with this bit set are made up by the device, not issued by a manufacturer.
        if ((bytes[0] & 2) != 0)
        {
            return PrivateAddress;
        }

        // Some prefixes are subdivided between manufacturers, so try the longest first.
        var hex = Convert.ToHexString(bytes);
        return Vendors.Value.GetValueOrDefault(hex[..9])
            ?? Vendors.Value.GetValueOrDefault(hex[..7])
            ?? Vendors.Value.GetValueOrDefault(hex[..6]);
    }

    public static string Format(PhysicalAddress mac) =>
        string.Join(':', mac.GetAddressBytes().Select(value => value.ToString("X2")));

    private static Dictionary<string, string> Load()
    {
        using var resource = typeof(MacVendors).Assembly.GetManifestResourceStream("mac-vendors.tsv.gz")
            ?? throw new InvalidOperationException("The manufacturer list is missing from the application.");
        using var reader = new StreamReader(new GZipStream(resource, CompressionMode.Decompress));

        var vendors = new Dictionary<string, string>();
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t');
            vendors[line[..tab]] = line[(tab + 1)..];
        }

        return vendors;
    }
}
