namespace SimpleIPScan.Core.Identification;

/// <summary>The TCP ports that are checked, chosen because they help to tell what a device is.</summary>
public static class KnownPorts
{
    private static readonly SortedDictionary<int, string> Names = new()
    {
        [21] = "FTP",
        [22] = "SSH",
        [23] = "Telnet",
        [53] = "DNS",
        [80] = "Web",
        [135] = "Windows RPC",
        [139] = "NetBIOS",
        [443] = "Secure web",
        [445] = "File sharing",
        [515] = "Printing",
        [548] = "Apple file sharing",
        [554] = "Video stream",
        [631] = "Printing",
        [1400] = "Sonos",
        [1883] = "MQTT",
        [3389] = "Remote Desktop",
        [5000] = "Web or AirPlay",
        [5001] = "Secure web",
        [5900] = "Screen sharing",
        [8000] = "Web",
        [8009] = "Chromecast",
        [8080] = "Web",
        [8123] = "Home Assistant",
        [8443] = "Secure web",
        [9100] = "Printing",
        [32400] = "Plex",
        [62078] = "iPhone or iPad",
    };

    public static IReadOnlyCollection<int> All => Names.Keys;

    public static string Describe(int port) => Names.TryGetValue(port, out var name) ? $"{port} ({name})" : $"{port}";
}
