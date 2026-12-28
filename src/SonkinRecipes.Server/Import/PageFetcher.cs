using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>
/// Fetches web pages and pictures that people link to. Anyone signed in can make the server open an address,
/// so it only ever connects to public ones and never to the network it stands in.
/// </summary>
public sealed class PageFetcher(HttpMessageHandler handler) : IDisposable
{
    const int MaxPageBytes = 8 * 1024 * 1024;
    const string Blocked = "This page would not let us read it. Some sites block importing or need a login.";

    readonly HttpClient _http = new(handler) { Timeout = TimeSpan.FromSeconds(30) };

    static PageFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>
    /// The check sits where the connection is made, so it also covers redirects and names that change
    /// address between the check and the visit. A proxy would hide the real address, so none is used.
    /// </summary>
    public static HttpMessageHandler PublicOnly() => new SocketsHttpHandler
    {
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        MaxAutomaticRedirections = 5,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        ConnectCallback = async (context, cancel) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel);
            var allowed = addresses.Where(IsPublic).ToArray();
            if (allowed.Length == 0) throw new ImportException("This address is not on the public internet, so the server will not open it.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancel);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // Only global addresses, without the ranges that carry an IPv4 address inside them.
            return (b[0] & 0xE0) == 0x20
                && !(b[0] == 0x20 && b[1] == 0x02)
                && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0)
                && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8);
        }
        return (b[0], b[1], b[2]) switch
        {
            (0 or 10 or 127 or >= 224, _, _) => false,
            (100, >= 64 and < 128, _) => false,
            (169, 254, _) => false,
            (172, >= 16 and < 32, _) => false,
            (192, 168, _) or (192, 0, 0 or 2) => false,
            (198, 18 or 19, _) or (198, 51, 100) => false,
            (203, 0, 113) => false,
            _ => true,
        };
    }

    public async Task<IHtmlDocument> GetPage(Uri url, CancellationToken cancel)
    {
        var (data, type, address) = await Get(url, "text/html,application/xhtml+xml;q=0.9", MaxPageBytes, cancel);
        if (type?.MediaType is not (null or "text/html" or "application/xhtml+xml"))
            throw new ImportException("This link does not lead to a web page.");

        var parser = new HtmlParser();
        using var stream = new MemoryStream(data);
        var document = EncodingFrom(type?.CharSet) is { } encoding
            ? parser.ParseDocument(encoding.GetString(data))
            : parser.ParseDocument(stream);
        SetHome(document, address);
        return document;
    }

    /// <summary>A page that somebody copied in their own browser. Nothing on it is run.</summary>
    public static IHtmlDocument Copied(string html, Uri address)
    {
        var document = new HtmlParser().ParseDocument(html);
        SetHome(document, address);
        return document;
    }

    /// <summary>Links on the page are relative to where it ended up after redirects.</summary>
    static void SetHome(IHtmlDocument document, Uri address)
    {
        if (document.QuerySelector("base[href]") is null)
        {
            var home = document.CreateElement("base");
            home.SetAttribute("href", address.AbsoluteUri);
            document.Head?.Prepend(home);
        }
    }

    /// <summary>A picture, or null when there is none to get. A missing picture never stops an import.</summary>
    public async Task<byte[]?> GetPicture(Uri url, int maxBytes, CancellationToken cancel)
    {
        try
        {
            return (await Get(url, "image/jpeg,image/png,image/webp;q=0.9", maxBytes, cancel)).Data;
        }
        catch (ImportException)
        {
            return null;
        }
    }

    async Task<(byte[] Data, MediaTypeHeaderValue? Type, Uri Address)> Get(Uri url, string accept, int maxBytes, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; RecipeImport/1.0)");
            request.Headers.TryAddWithoutValidation("Accept", accept);
            request.Headers.TryAddWithoutValidation("Accept-Language", "nb,no;q=0.9,en;q=0.8,*;q=0.5");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (!response.IsSuccessStatusCode)
                throw new ImportException(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone ? "There is no page at this address." : Blocked);

            using var copy = new MemoryStream();
            await using var body = await response.Content.ReadAsStreamAsync(cancel);
            var buffer = new byte[81920];
            for (int read; (read = await body.ReadAsync(buffer, cancel)) > 0;)
            {
                if (copy.Length + read > maxBytes) throw new ImportException("This page is too large to import.");
                copy.Write(buffer, 0, read);
            }
            return (copy.ToArray(), response.Content.Headers.ContentType, response.RequestMessage?.RequestUri ?? url);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            // The refusal above arrives wrapped by the HTTP client.
            if (e.InnerException is ImportException refused) throw refused;
            throw new ImportException("Could not reach this page. Check the link and try again.", e);
        }
    }

    static Encoding? EncodingFrom(string? name)
    {
        try
        {
            return string.IsNullOrWhiteSpace(name) ? null : Encoding.GetEncoding(name.Trim('"', '\'', ' '));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static ImportException NotReadable() => new(Blocked);

    public void Dispose() => _http.Dispose();
}
