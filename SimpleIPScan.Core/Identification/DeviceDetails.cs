namespace SimpleIPScan.Core.Identification;

/// <summary>What a closer look at a device found out. It comes from the device itself, so it may be wrong.</summary>
/// <remarks>Stored in the history file as JSON: renaming a property loses its saved values.</remarks>
public sealed record DeviceDetails
{
    /// <summary>The name the device announces for itself.</summary>
    public string? Name { get; init; }

    /// <summary>A guess, such as "Printer".</summary>
    public string? Type { get; init; }

    public string? Maker { get; init; }
    public string? Model { get; init; }

    /// <summary>The title of the device's web page.</summary>
    public string? WebTitle { get; init; }

    public string? WebAddress { get; init; }
    public IReadOnlyList<int> OpenPorts { get; init; } = [];

    /// <summary>Service types the device announces, such as "airplay".</summary>
    public IReadOnlyList<string> Services { get; init; } = [];

    /// <summary>
    /// Fills gaps from an earlier scan, as devices do not answer every question every time.
    /// Open ports are not kept, because a closed port is an answer too.
    /// </summary>
    public DeviceDetails FilledFrom(DeviceDetails? earlier) => earlier is null ? this : this with
    {
        Name = Name ?? earlier.Name,
        Type = Type ?? earlier.Type,
        Maker = Maker ?? earlier.Maker,
        Model = Model ?? earlier.Model,
        WebTitle = WebTitle ?? (WebAddress is null ? null : earlier.WebTitle),
        Services = Services.Count > 0 ? Services : earlier.Services,
    };

    /// <summary>Tidies text from a device for display. Returns null if nothing is left.</summary>
    internal static string? Clean(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var visible = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        var words = string.Join(' ', visible.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return words.Length == 0 ? null : words.Length <= 100 ? words : words[..99] + "…";
    }
}
