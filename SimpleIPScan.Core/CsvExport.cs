using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.Core;

public static class CsvExport
{
    public static void Write(TextWriter writer, IEnumerable<DeviceViewModel> devices)
    {
        WriteRow(writer, "IP Address", "Status", "Name", "Ping", "MAC Address", "Manufacturer",
            "Type", "Model", "Open Ports", "First Seen", "Last Seen");
        foreach (var device in devices)
        {
            WriteRow(writer, device.Address, device.StatusText, device.Name, device.Ping,
                device.MacAddress, device.Manufacturer, device.Type, device.Model,
                string.Join(' ', device.OpenPorts), device.FirstSeen, device.LastSeen);
        }
    }

    private static void WriteRow(TextWriter writer, params string[] values) =>
        writer.Write(string.Join(',', values.Select(Quote)) + "\r\n");

    private static string Quote(string value)
    {
        // Devices choose their own host names. Stop spreadsheets running one as a formula.
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0]))
        {
            value = "'" + value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
