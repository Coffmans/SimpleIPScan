namespace SimpleIPScan.Core.Identification;

/// <summary>Guesses what a device is. The clearest signs come first, and no guess is better than a wild one.</summary>
internal static class DeviceTypes
{
    public static string? Guess(
        bool isGateway, IReadOnlyCollection<int> ports, IReadOnlyCollection<string> services,
        string? model, string? maker, string? upnpType)
    {
        bool Port(params int[] any) => any.Any(ports.Contains);
        bool Service(params string[] any) => any.Any(services.Contains);
        bool Model(params string[] any) =>
            any.Any(start => model?.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true);
        bool Maker(params string[] any) =>
            any.Any(name => maker?.Contains(name, StringComparison.OrdinalIgnoreCase) == true);
        bool Upnp(string type) => upnpType?.Contains(type, StringComparison.OrdinalIgnoreCase) == true;

        return
            isGateway || Upnp("InternetGatewayDevice") ? "Router"
            : Model("iPhone") ? "iPhone"
            : Model("iPad") ? "iPad"
            : Model("Mac", "iMac") ? "Mac"
            : Model("AppleTV") ? "Apple TV"
            : Model("AudioAccessory") ? "HomePod"
            : Port(62078) ? "iPhone or iPad"
            : Maker("Synology", "QNAP") ? "Network storage"
            : Port(9100, 515) || Service("pdl-datastream", "printer") ? "Printer"
            : Port(1400) || Service("sonos") ? "Speaker"
            : Service("googlecast") || Upnp("MediaRenderer") ? "TV or speaker"
            : Service("axis-video") ? "Camera"
            : Port(3389) || (Port(135) && Port(445)) ? "Windows PC"
            : Service("home-assistant", "hap") || Port(8123) ? "Smart home"
            : Port(554) ? "Camera"
            : null;
    }
}
