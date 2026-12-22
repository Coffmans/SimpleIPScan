# SimpleIPScan

I wanted to scan my network to discover the devices on my network associated with IP addresses. 

I could have easily found a free IP scanner but I wanted to create one that fits my needs.

![The main window, showing example devices](docs/screenshot.png)

It checks every address in the desired range (start to end) and shows, for each one:

- **Status**: *Online* if a device answered, *Offline* if it was found by an earlier scan but did not answer this one, or *DNS name only* if nothing but DNS knows about the address
- **Name**: the one you gave the device, its host name from reverse DNS, or the name it announces itself
- **Ping** time (*No reply* means the device ignores pings but was found with ARP)
- **MAC address** and **manufacturer**, for devices on the same subnet as your computer

With **Identify devices** ticked, it then takes a closer look at each device that is online:

- **Open ports**, out of about 25 common ones
- **Web page** title
- **Name, model and services** that the device announces with mDNS (Bonjour), UPnP or NetBIOS
- **Likely type**, such as *Printer* or *Router*. This is a guess based on all of the above.

Only scan networks that you own or are allowed to scan. Checking ports can set off security alerts, for example on a company network.

Many phones use a randomized MAC address, so their manufacturer is often unknown.

You can sort and search the list, export it as a CSV file, and open a device in your browser or with Remote Desktop. The window follows the Windows light or dark theme unless you choose one.

## History

Devices are remembered between scans. Each scan is compared with the ones before it, and the **Changes** tab lists new devices, devices that came online or went offline, and changed addresses and host names.

A device is recognized by its MAC address, so its name and history stay with it when its IP address changes. Devices on another subnet have no MAC address, so they are recognized by IP address only. A device that changes its randomized MAC address counts as new.

The history is in `%LOCALAPPDATA%\SimpleIPScan\history.db`. It never leaves your computer.

## Scheduled scans

Press **Schedule...** to repeat the scan, from every 15 minutes to once a day. You get a Windows notification when a device is found that was never seen before.

- While scans are scheduled, closing the window keeps the app running beside the clock. Right-click its icon to exit.
- Scheduled scans only run on the network they were set up on, which is recognized by its router. On other networks they wait.
- **Start with Windows** starts the app beside the clock when you sign in. Turn it off before you delete or move the app.
- Scheduled scans only take a closer look at devices that were not identified before.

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
