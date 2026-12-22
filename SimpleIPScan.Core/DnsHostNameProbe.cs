using System.Net;
using DnsClient;

namespace SimpleIPScan.Core;

/// <summary>Finds host names with reverse DNS lookups against the system's DNS servers.</summary>
public sealed class DnsHostNameProbe : IHostNameProbe
{
    private readonly ILookupClient _client;

    public DnsHostNameProbe()
        : this(new LookupClient(DefaultOptions(new LookupClientOptions())))
    {
    }

    public DnsHostNameProbe(IPEndPoint server)
        : this(new LookupClient(DefaultOptions(new LookupClientOptions(server))))
    {
    }

    private DnsHostNameProbe(ILookupClient client) => _client = client;

    private static LookupClientOptions DefaultOptions(LookupClientOptions options)
    {
        // UDP first, as many home routers do not answer DNS over TCP.
        options.UseTcpFallback = true;
        options.Timeout = TimeSpan.FromSeconds(2);
        options.Retries = 1;
        return options;
    }

    public async Task<HostNameResult> FindAsync(IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _client.QueryReverseAsync(address, cancellationToken).ConfigureAwait(false);
            var name = response.Answers.PtrRecords().FirstOrDefault()?.PtrDomainName.Value.TrimEnd('.');

            if (!string.IsNullOrEmpty(name))
            {
                return new HostNameResult(name);
            }

            // "No such name" is a real answer. Anything else means the server could not say.
            var answered = response.Header.ResponseCode is DnsHeaderResponseCode.NoError
                or DnsHeaderResponseCode.NotExistentDomain;
            return new HostNameResult(null, Failed: !answered);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new HostNameResult(null, Failed: true);
        }
    }
}
