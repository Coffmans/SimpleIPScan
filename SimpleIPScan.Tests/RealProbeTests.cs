using System.Net;
using System.Net.Sockets;
using System.Text;
using SimpleIPScan.Core;

namespace SimpleIPScan.Tests;

/// <summary>Runs the real ping and DNS code against this computer.</summary>
public class RealProbeTests
{
    private static readonly IPAddress Target = IPAddress.Parse("192.168.1.20");

    [Fact]
    public async Task Ping_reaches_this_computer() =>
        Assert.NotNull(await new PingProbe().PingAsync(IPAddress.Loopback, default));

    [Fact]
    public async Task Dns_works_with_a_server_that_only_supports_udp()
    {
        using var server = new UdpDnsServer(responseCode: 0, name: "printer");
        Assert.Equal(new HostNameResult("printer"), await new DnsHostNameProbe(server.EndPoint).FindAsync(Target, default));
    }

    [Theory]
    [InlineData(3, false)] // No such name
    [InlineData(2, true)] // Server failure
    public async Task Dns_tells_a_missing_name_from_a_failure(byte responseCode, bool failed)
    {
        using var server = new UdpDnsServer(responseCode, name: null);
        Assert.Equal(new HostNameResult(null, failed), await new DnsHostNameProbe(server.EndPoint).FindAsync(Target, default));
    }

    [Fact]
    public async Task Dns_server_that_never_answers_is_a_failure()
    {
        using var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var probe = new DnsHostNameProbe((IPEndPoint)silent.Client.LocalEndPoint!);
        Assert.True((await probe.FindAsync(Target, default)).Failed);
    }

    private sealed class UdpDnsServer : IDisposable
    {
        private readonly UdpClient _socket = new(new IPEndPoint(IPAddress.Loopback, 0));

        public UdpDnsServer(byte responseCode, string? name) => _ = RunAsync(responseCode, name);

        public IPEndPoint EndPoint => (IPEndPoint)_socket.Client.LocalEndPoint!;

        public void Dispose() => _socket.Dispose();

        private async Task RunAsync(byte responseCode, string? name)
        {
            try
            {
                while (true)
                {
                    var request = await _socket.ReceiveAsync();
                    await _socket.SendAsync(Reply(request.Buffer, responseCode, name), request.RemoteEndPoint);
                }
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException)
            {
            }
        }

        private static byte[] Reply(byte[] query, byte responseCode, string? name)
        {
            var end = 12;
            while (query[end] != 0)
            {
                end += query[end] + 1;
            }

            var question = query[12..(end + 5)];
            byte[] header = [query[0], query[1], 0x81, (byte)(0x80 | responseCode), 0, 1, 0, (byte)(name is null ? 0 : 1), 0, 0, 0, 0];
            if (name is null)
            {
                return [.. header, .. question];
            }

            byte[] data = [(byte)name.Length, .. Encoding.ASCII.GetBytes(name), 0];
            return [.. header, .. question, 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 60, 0, (byte)data.Length, .. data];
        }
    }
}
