namespace SimpleIPScan.Core.Scheduling;

/// <summary>
/// Tells networks apart by their router. Many networks use the same addresses,
/// so the router's MAC address is used if it is known.
/// </summary>
public sealed record NetworkIdentity(string Gateway, string? GatewayMac)
{
    /// <returns>Null if this computer is not connected to a network.</returns>
    public static async Task<NetworkIdentity?> FindAsync(
        IReadOnlyList<LocalSubnet> subnets, IMacAddressProbe macAddressProbe, CancellationToken cancellationToken)
    {
        if (LocalNetwork.FindPrimary(subnets)?.Gateway is not { } gateway)
        {
            return null;
        }

        var mac = await macAddressProbe.FindAsync(gateway, cancellationToken).ConfigureAwait(false);
        return new NetworkIdentity(gateway.ToString(), mac is null ? null : MacVendors.Format(mac));
    }

    /// <summary>Whether another identity, found now, is the same network as this saved one.</summary>
    public bool Matches(NetworkIdentity? current) =>
        current is not null &&
        (GatewayMac is null ? Gateway == current.Gateway : GatewayMac == current.GatewayMac);
}
