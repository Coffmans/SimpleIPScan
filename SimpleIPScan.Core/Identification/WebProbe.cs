using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SimpleIPScan.Core.Identification;

public sealed record WebPage(string Address, string? Title);

public sealed record UpnpDescription(string? Name, string? Maker, string? Model, string? DeviceType);

/// <summary>Reads web pages and UPnP descriptions from devices.</summary>
public sealed partial class WebProbe : IDisposable
{
    private const int MaxBytes = 256 * 1024;
    private const int MaxRedirects = 3;

    private static readonly (int Port, string Scheme)[] WebPorts =
    [
        (80, "http"), (443, "https"), (8080, "http"), (8443, "https"), (8123, "http"),
        (5000, "http"), (5001, "https"), (8000, "http"),
    ];

    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, // Followed below, but only within the same device.
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        SslOptions =
        {
            // Devices on a home network sign their own certificates. Nothing secret is sent to them.
            RemoteCertificateValidationCallback = (_, _, _, _) => true,
        },
    })
    {
        Timeout = TimeSpan.FromSeconds(4),
    };

    public void Dispose() => _client.Dispose();

    /// <summary>Finds the device's web page: the first with a title, or else the first that answers.</summary>
    public async Task<WebPage?> FindPageAsync(
        IPAddress address, IReadOnlyCollection<int> openPorts, CancellationToken cancellationToken)
    {
        WebPage? untitled = null;
        foreach (var (port, scheme) in WebPorts.Where(web => openPorts.Contains(web.Port)))
        {
            var page = await ReadPageAsync(new UriBuilder(scheme, address.ToString(), port).Uri, cancellationToken)
                .ConfigureAwait(false);
            if (page?.Title is not null)
            {
                return page;
            }

            untitled ??= page;
        }

        return untitled;
    }

    public async Task<WebPage?> ReadPageAsync(Uri start, CancellationToken cancellationToken)
    {
        var address = start;
        for (var redirects = 0; redirects <= MaxRedirects; redirects++)
        {
            var (text, redirect) = await GetAsync(address, cancellationToken).ConfigureAwait(false);
            if (redirect is not null && redirect.Host == start.Host && redirect.Scheme is "http" or "https")
            {
                address = redirect;
                continue;
            }

            if (text is null)
            {
                // A redirect to elsewhere is not followed, but it does show that there is a page.
                return redirect is null ? null : new WebPage(start.ToString(), null);
            }

            var title = TitlePattern().Match(text);
            return new WebPage(start.ToString(),
                title.Success ? DeviceDetails.Clean(WebUtility.HtmlDecode(title.Groups[1].Value)) : null);
        }

        return null;
    }

    /// <param name="location">Where the device says its description is.</param>
    /// <param name="device">The device that said so. Descriptions anywhere else are ignored.</param>
    public async Task<UpnpDescription?> ReadDescriptionAsync(
        string location, IPAddress device, CancellationToken cancellationToken)
    {
        // Anyone on the network can send an address, so never fetch from another machine because of it.
        if (!Uri.TryCreate(location, UriKind.Absolute, out var uri) || uri.Scheme != "http" ||
            !IPAddress.TryParse(uri.Host, out var host) || !host.Equals(device))
        {
            return null;
        }

        var (text, _) = await GetAsync(uri, cancellationToken).ConfigureAwait(false);
        return text is null ? null : ParseDescription(text);
    }

    internal static UpnpDescription? ParseDescription(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var device = XDocument.Load(reader).Descendants().FirstOrDefault(element => element.Name.LocalName == "device");
            if (device is null)
            {
                return null;
            }

            string? Value(string name) =>
                DeviceDetails.Clean(device.Elements().FirstOrDefault(element => element.Name.LocalName == name)?.Value);

            return new UpnpDescription(Value("friendlyName"), Value("manufacturer"), Value("modelName"), Value("deviceType"));
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private async Task<(string? Text, Uri? Redirect)> GetAsync(Uri address, CancellationToken cancellationToken)
    {
        // The client's own timeout does not cover reading the content.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_client.Timeout);
        try
        {
            using var response = await _client
                .GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);

            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                return (null, new Uri(address, location));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[MaxBytes];
            var length = await stream.ReadAtLeastAsync(buffer, MaxBytes, throwOnEndOfStream: false, timeout.Token)
                .ConfigureAwait(false);
            return (GetEncoding(response.Content.Headers.ContentType?.CharSet).GetString(buffer, 0, length), null);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested &&
            e is HttpRequestException or IOException or OperationCanceledException or UriFormatException)
        {
            return (null, null);
        }
    }

    private static Encoding GetEncoding(string? name)
    {
        try
        {
            return name is null ? Encoding.UTF8 : Encoding.GetEncoding(name.Trim('"'));
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitlePattern();
}
