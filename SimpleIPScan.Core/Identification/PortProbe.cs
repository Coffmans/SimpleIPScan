using System.Net;
using System.Net.Sockets;

namespace SimpleIPScan.Core.Identification;

/// <summary>Finds open TCP ports by connecting to them and hanging up straight away.</summary>
public sealed class PortProbe(IReadOnlyCollection<int>? ports = null)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1.5);

    private readonly IReadOnlyCollection<int> _ports = ports ?? KnownPorts.All;

    public async Task<IReadOnlyList<int>> FindOpenAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var checks = _ports.Select(async port => (Port: port, IsOpen: await IsOpenAsync(address, port, cancellationToken)));
        var results = await Task.WhenAll(checks).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return results.Where(result => result.IsOpen).Select(result => result.Port).Order().ToList();
    }

    // Most ports are closed, so this uses the API that reports failures without an exception for each.
    private static async Task<bool> IsOpenAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var connect = new SocketAsyncEventArgs { RemoteEndPoint = new IPEndPoint(address, port) };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connect.Completed += (_, _) => done.TrySetResult();

        if (socket.ConnectAsync(connect))
        {
            timeout.CancelAfter(Timeout);
            await using (timeout.Token.Register(() => Socket.CancelConnectAsync(connect)))
            {
                await done.Task.ConfigureAwait(false);
            }
        }

        return connect.SocketError == SocketError.Success;
    }
}
