# SimpleIPScan

I wanted to scan my network to discover the devices on my network associated with IP addresses. 

I could have easily found a free IP scanner but I wanted to create one that fits my needs.

It checks every address in the desired range (start to end) and shows, for each one:

- **Status**: *Online* if a device answered, or *Offline, name in DNS* if nothing answered but DNS still has a name for the address
- **Host name**, from reverse DNS
- **Ping** time (*No reply* means the device ignores pings but was found with ARP)
- **MAC address** and **manufacturer**, for devices on the same subnet as your computer

Many phones use a randomized MAC address, so their manufacturer cannot be shown.

You can sort and search the list, export it as a CSV file, and open a device in your browser or with Remote Desktop. The window follows the Windows light or dark theme unless you choose one.

## Building

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet run --project SimpleIPScan.App
dotnet test
```

| Project | Contents |
|---|---|
| `SimpleIPScan.App` | The WPF window |
| `SimpleIPScan.Core` | The scanning code and the window's logic, with no user interface code |
| `SimpleIPScan.Tests` | Tests for `SimpleIPScan.Core` |
| `SimpleIPScan.App.Tests` | Opens the real window with a made-up network |

## Screenshot

This is from an earlier version.

<img width="607" height="787" alt="image" src="https://github.com/user-attachments/assets/723bcb06-f842-4baa-bc50-952f51fcff24" />

