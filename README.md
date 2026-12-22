# SimpleIPScan

I wanted to scan my network to discover the devices on my network associated with IP addresses. 

I could have easily found a free IP scanner but I wanted to create one that fits my needs.

![The main window, showing example devices](docs/screenshot.png)

It checks every address in the desired range (start to end) and shows, for each one:

- **Status**: *Online* if a device answered, *Offline* if it was found by an earlier scan but did not answer this one, or *Offline, name in DNS* if only DNS knows about the address
- **Name**: the one you gave the device, or its host name from reverse DNS
- **Ping** time (*No reply* means the device ignores pings but was found with ARP)
- **MAC address** and **manufacturer**, for devices on the same subnet as your computer

Many phones use a randomized MAC address, so their manufacturer cannot be shown.

You can sort and search the list, export it as a CSV file, and open a device in your browser or with Remote Desktop. The window follows the Windows light or dark theme unless you choose one.

## History

Devices are remembered between scans. Each scan is compared with the ones before it, and the **Changes** tab lists new devices, devices that came online or went offline, and changed addresses and host names.

A device is recognized by its MAC address, so its name and history stay with it when its IP address changes. Devices on another subnet have no MAC address, so they are recognized by IP address only. A device that changes its randomized MAC address counts as new.

The history is in `%LOCALAPPDATA%\SimpleIPScan\history.db`. It never leaves your computer.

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
