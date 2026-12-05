using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using DnsClient;
using DnsClient.Protocol;

namespace FmAiCommentary;

internal sealed record BackgroundPage(Uri Url, string Title, string Text, bool TemporaryFailure = false);

internal sealed class BackgroundPageReader : IDisposable
{
    private const int MaxPageBytes = 2 * 1024 * 1024;
    private readonly HttpClient http;
    internal BackgroundPageReader() : this(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, Credentials = null,
        AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = ConnectPublic
    }) { }

    internal BackgroundPageReader(HttpMessageHandler transport)
    {
        http = new HttpClient(transport) { Timeout = TimeSpan.FromSeconds(5) };
    }

    internal static Uri PageAddress(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps ||
            !address.IsDefaultPort || address.UserInfo.Length != 0 || address.HostNameType == UriHostNameType.Unknown ||
            address.IsLoopback || !address.IdnHost.Contains('.') && address.HostNameType == UriHostNameType.Dns ||
            IPAddress.TryParse(address.IdnHost, out var ip) && !IsPublic(ip)) return null;
        return new UriBuilder(address) { Fragment = "" }.Uri;
    }

    internal async Task<BackgroundPage> Read(Uri address, CancellationToken token)
    {
        var visited = new System.Collections.Generic.HashSet<Uri>();
        for (var redirects = 0; redirects <= 2; redirects++)
        {
            if (address == null || !visited.Add(address)) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("FM-AI-Commentary/1.0");
            request.Headers.Accept.ParseAdd("text/html, application/xhtml+xml, text/plain");
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)reply.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (reply.Headers.Location is not { } next || !Uri.TryCreate(address, next, out var target)) return null;
                address = PageAddress(target.AbsoluteUri);
                continue;
            }
            if ((int)reply.StatusCode is 408 or 425 or 429 or >= 500) return new(null, null, null, true);
            if (!reply.IsSuccessStatusCode || reply.Content.Headers.ContentLength > MaxPageBytes) return null;
            var mediaType = reply.Content.Headers.ContentType?.MediaType;
            if (mediaType is not ("text/html" or "application/xhtml+xml" or "text/plain")) return null;
            using var stream = await reply.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var bytes = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                if (count == 0) break;
                if (bytes.Length + count > MaxPageBytes) return null;
                bytes.Write(buffer, 0, count);
            }
            bytes.Position = 0;
            var encoding = Encoding.UTF8;
            if (reply.Content.Headers.ContentType?.CharSet is { Length: > 0 } charset)
            {
                try { encoding = Encoding.GetEncoding(charset.Trim('"')); }
                catch (ArgumentException) { }
            }
            using var text = new StreamReader(bytes, encoding);
            return Parse(address, text.ReadToEnd(), mediaType);
        }
        return null;
    }

    internal static string NormalizeLine(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static BackgroundPage Parse(Uri address, string body, string mediaType)
    {
        if (mediaType == "text/plain") return new(address, address.Host,
            string.Join("\n", body.Split('\n').Select(NormalizeLine)));
        var html = new HtmlDocument { OptionMaxNestedChildNodes = 256 };
        html.LoadHtml(body);
        var heading = html.DocumentNode.SelectSingleNode("//title");
        var title = heading == null ? "" : NormalizeLine(WebUtility.HtmlDecode(heading.InnerText));
        if (title.Length == 0) title = address.Host;
        if (title.Length > 300) title = title[..300];
        var content = html.DocumentNode.SelectSingleNode("//article[.//p]") ??
            html.DocumentNode.SelectSingleNode("//main") ?? html.DocumentNode.SelectSingleNode("//body") ?? html.DocumentNode;
        var result = new StringBuilder();
        TextFrom(content, result);
        return new(address, title, string.Join("\n", result.ToString().Split('\n').Select(NormalizeLine).Where(x => x.Length != 0)));
    }

    private static void TextFrom(HtmlNode node, StringBuilder text)
    {
        if (node.Name is "script" or "style" or "noscript" or "template" or "svg" or "iframe" or "object" or
            "head" or "nav" or "aside" or "header" or "footer" or "form" or "button" or "select" ||
            node.Attributes["hidden"] != null) return;
        if (node.NodeType == HtmlNodeType.Text)
        {
            text.Append(Regex.Replace(WebUtility.HtmlDecode(node.InnerText), @"\s+", " "));
            return;
        }
        var block = node.Name is "p" or "div" or "section" or "article" or "li" or "blockquote" or "br" or
            "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "tr" or "td";
        if (block) text.Append('\n');
        foreach (var child in node.ChildNodes) TextFrom(child, text);
        if (block) text.Append('\n');
    }

    private static async ValueTask<Stream> ConnectPublic(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host).WaitAsync(token).ConfigureAwait(false);
        // A tunnel may return only synthetic addresses. Ask the machine's other configured name servers,
        // then pin the socket to the independently checked public result. TLS still uses the original host name.
        if (addresses.Length > 0 && addresses.All(IsProxyAlias) && !IPAddress.TryParse(endpoint.Host, out _))
            addresses = await LookupAcrossAdapters(endpoint.Host, token).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(ip => !IsPublic(ip)))
            throw new HttpRequestException("网页地址解析到非公开网络。");
        return await Connect(addresses, endpoint.Port, token).ConfigureAwait(false);
    }

    private static async Task<IPAddress[]> LookupAcrossAdapters(string host, CancellationToken token)
    {
        var servers = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .SelectMany(n => n.GetIPProperties().DnsAddresses)
            .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IsProxyAlias(ip) && !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.Any))
            .Distinct().Take(2).Select(ip => new NameServer(ip)).ToArray();
        if (servers.Length == 0) return Array.Empty<IPAddress>();
        var settings = new LookupClientOptions(servers) { Retries = 0, Timeout = TimeSpan.FromSeconds(1), ThrowDnsErrors = false };
        try
        {
            var result = await new LookupClient(settings).QueryAsync(host, QueryType.A, cancellationToken: token).ConfigureAwait(false);
            return result.Answers.OfType<ARecord>().Select(record => record.Address).ToArray();
        }
        catch (DnsResponseException) { return Array.Empty<IPAddress>(); }
    }

    private static bool IsProxyAlias(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 198 && bytes[1] is 18 or 19;
    }

    private static async ValueTask<Stream> Connect(IPAddress[] addresses, int port, CancellationToken token)
    {
        foreach (var ip in addresses)
        {
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(ip, port), token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) { socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
        throw new HttpRequestException("网页连接暂不可用。");
    }

    private static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var ip = address.GetAddressBytes();
        if (ip.Length == 16)
            return (ip[0] & 0xe0) == 0x20 && !(ip[0] == 0x20 && (ip[1] == 2 || ip[1] == 1 &&
                (ip[2] <= 1 || ip[2] == 0x0d && ip[3] == 0xb8))) && !(ip[0] == 0x3f && ip[1] == 0xff);
        return ip[0] is not (0 or 10 or 127 or >= 224) && !(ip[0] == 100 && ip[1] is >= 64 and <= 127) &&
            !(ip[0] == 169 && ip[1] == 254) && !(ip[0] == 172 && ip[1] is >= 16 and <= 31) &&
            !(ip[0] == 192 && (ip[1] is 0 or 168 || ip[1] == 88 && ip[2] == 99)) &&
            !(ip[0] == 198 && (ip[1] is 18 or 19 || ip[1] == 51 && ip[2] == 100)) &&
            !(ip[0] == 203 && ip[1] == 0 && ip[2] == 113);
    }

    public void Dispose() => http.Dispose();
}
