using SimpleIPScan.Core.History;

namespace SimpleIPScan.Core.ViewModels;

/// <summary>One row of the list of changes.</summary>
public sealed class ChangeViewModel(DeviceChange change)
{
    public ChangeKind Kind => change.Kind;
    public DateTimeOffset TimeSort => change.Time;
    public string Time { get; } = $"{change.Time.ToLocalTime():g}";
    public string DeviceName => change.DeviceName;
    public string Address => change.Address;
    public string Details => change.Details;

    public string KindText => Kind switch
    {
        ChangeKind.NewDevice => "New device",
        ChangeKind.CameOnline => "Came online",
        ChangeKind.WentOffline => "Went offline",
        ChangeKind.AddressChanged => "New IP address",
        ChangeKind.HostNameChanged => "New host name",
        _ => "Other",
    };
}
