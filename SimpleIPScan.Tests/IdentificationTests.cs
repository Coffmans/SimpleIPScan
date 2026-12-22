using System.Net;
using System.Net.Sockets;
using System.Text;
using SimpleIPScan.Core;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Tests;

/// <summary>Runs the real identification code against small servers on this computer.</summary>
public class IdentificationTests
{
    private static readonly IPAddress Loopback = IPAddress.Loopback;

    [Fact]
    public async Task Finds_open_ports_only()
    {
        using var open = new TcpListener(Loopback, 0);
        open.Start();
        using var closed = new TcpListener(Loopback, 0);
        closed.Start();
        var (openPort, closedPort) = (((IPEndPoint)open.LocalEndpoint).Port, ((IPEndPoint)closed.LocalEndpoint).Port);
        closed.Stop();

        Assert.Equal([openPort], await new PortProbe([openPort, closedPort]).FindOpenAsync(Loopback, default));
    }

    [Fact]
    public async Task Port_checks_can_be_cancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new PortProbe([81, 82]).FindOpenAsync(Loopback, source.Token));
    }

    [Fact]
    public async Task Reads_web_page_titles_and_follows_redirects_on_the_same_device()
    {
        using var server = new WebServer(path => path switch
        {
            "/" => "HTTP/1.1 302 Found\r\nLocation: /login\r\nContent-Length: 0\r\n\r\n",
            "/login" => WebServer.Page("<html><TITLE lang=en>\n  Tom &amp; Jerry's\t router </TITLE>"),
            "/away" => "HTTP/1.1 302 Found\r\nLocation: http://192.0.2.1/\r\nContent-Length: 0\r\n\r\n",
            "/loop" => "HTTP/1.1 302 Found\r\nLocation: /loop\r\nContent-Length: 0\r\n\r\n",
            _ => WebServer.Page("no title"),
        });
        using var web = new WebProbe();

        Assert.Equal("Tom & Jerry's router", (await web.ReadPageAsync(server.Address("/"), default))?.Title);
        Assert.Equal(new WebPage(server.Address("/away").ToString(), null), await web.ReadPageAsync(server.Address("/away"), default));
        Assert.Equal(new WebPage(server.Address("/x").ToString(), null), await web.ReadPageAsync(server.Address("/x"), default));
        Assert.Null(await web.ReadPageAsync(server.Address("/loop"), default));
    }

    [Fact]
    public async Task Reads_upnp_descriptions_only_from_the_device_itself()
    {
        using var server = new WebServer(_ => WebServer.Page("""
            <?xml version="1.0"?><root xmlns="urn:schemas-upnp-org:device-1-0"><device>
            <deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType>
            <friendlyName>Living room</friendlyName><manufacturer>Acme</manufacturer><modelName>TV 9</modelName>
            </device></root>
            """));
        using var web = new WebProbe();
        var location = server.Address("/d.xml").ToString();

        Assert.Equal(
            new UpnpDescription("Living room", "Acme", "TV 9", "urn:schemas-upnp-org:device:MediaRenderer:1"),
            await web.ReadDescriptionAsync(location, Loopback, default));
        Assert.Equal(1, server.Requests);

        Assert.Null(await web.ReadDescriptionAsync(location, IPAddress.Parse("10.0.0.1"), default));
        Assert.Null(await web.ReadDescriptionAsync("file:///etc/passwd", Loopback, default));
        Assert.Null(await web.ReadDescriptionAsync("nonsense", Loopback, default));
        Assert.Equal(1, server.Requests);
    }

    [Theory]
    [InlineData("not xml")]
    [InlineData("<root/>")]
    [InlineData("<!DOCTYPE a [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><root><device><friendlyName>&x;</friendlyName></device></root>")]
    public void Rejects_bad_descriptions(string xml) => Assert.Null(WebProbe.ParseDescription(xml));

    [Fact]
    public async Task Reads_netbios_names()
    {
        byte[] Entry(string name, byte type, byte flags) => [.. Encoding.ASCII.GetBytes(name.PadRight(15)), type, flags, 0];
        byte[] reply = [.. new byte[56], 3, .. Entry("WORKGROUP", 0, 0x84), .. Entry("OFFICE-PC", 0x20, 4), .. Entry("OFFICE-PC", 0, 4)];
        using var server = new UdpServer(reply);

        Assert.Equal("OFFICE-PC", await new NetBiosProbe(server.EndPoint.Port).FindNameAsync(Loopback, default));
        Assert.Null(NetBiosProbe.ParseName(reply.AsSpan(0, 60)));
        Assert.Null(NetBiosProbe.ParseName([]));
    }

    [Fact]
    public async Task Reads_mdns_announcements()
    {
        // The second record's name and the first's target are written as pointers, as real devices do.
        byte[] Name(params string[] parts) => [.. parts.SelectMany(part => (byte[])[(byte)Encoding.UTF8.GetByteCount(part), .. Encoding.UTF8.GetBytes(part)])];
        byte[] Record(byte[] name, byte type, byte[] data) => [.. name, 0, type, 0, 1, 0, 0, 0, 60, 0, (byte)data.Length, .. data];
        byte[] header = [0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 3];
        byte[] type = [.. Name("_googlecast", "_tcp", "local"), 0];
        byte[] instance = [.. Name("Cast.1"), 0xC0, 12];
        byte[] ptr = Record(type, 12, instance);
        var instanceAt = (byte)(12 + type.Length + 10);
        byte[] srv = Record([0xC0, instanceAt], 33, [0, 0, 0, 0, 0x1F, 0x49, .. Name("cast-host", "local"), 0]);
        byte[] txt = Record([0xC0, instanceAt], 16, Name("md=Chromecast", "fn=Küche TV", "bad"));
        byte[] a = Record([.. Name("cast-host", "local"), 0], 1, [127, 0, 0, 1]);
        using var server = new UdpServer([.. header, .. ptr, .. srv, .. txt, .. a]);

        var found = await MdnsProbe.FindAsync(Loopback, default, server.EndPoint);
        var info = found[Loopback];
        Assert.Equal(("cast-host", "Küche TV", "Chromecast"), (info.HostName, info.FriendlyName, info.Model));
        Assert.Equal(["googlecast"], info.Services);
    }

    [Fact]
    public void Survives_damaged_and_random_messages()
    {
        // A name that points to itself.
        Assert.Empty(DnsMessage.ReadRecords([0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 0, 0, 0]));

        var random = new Random(1);
        var buffer = new byte[200];
        for (var round = 0; round < 50_000; round++)
        {
            random.NextBytes(buffer);
            buffer[2] |= 0x80;
            var message = buffer.AsSpan(0, random.Next(buffer.Length));
            MdnsProbe.Interpret(Loopback, DnsMessage.ReadRecords(message));
            NetBiosProbe.ParseName(message);
        }
    }

    [Fact]
    public async Task Reads_upnp_announcements()
    {
        using var server = new UdpServer(Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nLocation: http://127.0.0.1:80/d.xml\r\n\r\n"));
        var found = await SsdpProbe.FindAsync(Loopback, default, server.EndPoint);
        Assert.Equal(["http://127.0.0.1:80/d.xml"], found[Loopback]);
        Assert.Null(SsdpProbe.ParseLocation("NOTIFY * HTTP/1.1\r\nLocation: x"u8.ToArray()));
        Assert.Null(SsdpProbe.ParseLocation([]));
    }

    [Theory]
    [InlineData(true, new int[0], new string[0], null, null, "Router")]
    [InlineData(false, new[] { 80, 9100 }, new string[0], null, null, "Printer")]
    [InlineData(false, new[] { 5000 }, new[] { "airplay" }, "MacBookPro18,3", null, "Mac")]
    [InlineData(false, new[] { 135, 445 }, new string[0], null, null, "Windows PC")]
    [InlineData(false, new[] { 8009 }, new[] { "googlecast" }, "Chromecast", null, "TV or speaker")]
    [InlineData(false, new[] { 445, 5000 }, new[] { "smb" }, null, "Synology Incorporated", "Network storage")]
    [InlineData(false, new[] { 22, 80 }, new string[0], null, null, null)]
    public void Guesses_types(bool gateway, int[] ports, string[] services, string? model, string? maker, string? expected) =>
        Assert.Equal(expected, DeviceTypes.Guess(gateway, ports, services, model, maker, upnpType: null));

    [Fact]
    public async Task Identifies_a_device_and_stops_when_cancelled()
    {
        // This computer, as seen from no particular network, so nothing is sent to others.
        var device = new ScanResult { Address = Loopback, PingTime = TimeSpan.Zero };
        var identifier = new DeviceIdentifier([]);
        var found = new List<IPAddress>();

        await identifier.IdentifyAsync([device], (address, _) => found.Add(address), default);
        Assert.Equal([Loopback], found);

        using var source = new CancellationTokenSource();
        source.Cancel();
        await identifier.IdentifyAsync([device], (address, _) => found.Add(address), source.Token);
        Assert.Single(found);
    }

    private sealed class UdpServer : IDisposable
    {
        private readonly UdpClient _socket = new(new IPEndPoint(Loopback, 0));

        public UdpServer(byte[] reply) => _ = RunAsync(reply);

        public IPEndPoint EndPoint => (IPEndPoint)_socket.Client.LocalEndPoint!;

        public void Dispose() => _socket.Dispose();

        private async Task RunAsync(byte[] reply)
        {
            while (true)
            {
                try
                {
                    var request = await _socket.ReceiveAsync();
                    await _socket.SendAsync(reply, request.RemoteEndPoint);
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset)
                {
                }
                catch (Exception e) when (e is ObjectDisposedException or SocketException)
                {
                    return;
                }
            }
        }
    }

    private sealed class WebServer : IDisposable
    {
        private readonly TcpListener _listener = new(Loopback, 0);

        public WebServer(Func<string, string> respond)
        {
            _listener.Start();
            _ = RunAsync(respond);
        }

        public int Requests { get; private set; }

        public Uri Address(string path) => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{path}");

        public static string Page(string content) =>
            $"HTTP/1.1 200 OK\r\nContent-Length: {Encoding.UTF8.GetByteCount(content)}\r\n\r\n{content}";

        public void Dispose() => _listener.Stop();

        private async Task RunAsync(Func<string, string> respond)
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var reader = new StreamReader(stream);
                    var request = await reader.ReadLineAsync();
                    while (await reader.ReadLineAsync() is { Length: > 0 })
                    {
                    }

                    Requests++;
                    var response = respond(request!.Split(' ')[1]).Replace("\r\n\r\n", "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
            }
        }
    }
}
