using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MealPlanner.Domain.Web;

/// <summary>
/// Reads web pages whose address a person typed or saved. Such an address could point back into the home network, so
/// only public ones are opened. The check sits where the connection is made, on the address actually connected to. That
/// covers redirects, and names that point at a private address, without any extra code for them.
/// </summary>
public sealed class PublicWebReader : IDisposable
{
    public enum Outcome { Ok, Refused, Failed }

    /// <param name="Address">Where the page was found, after redirects.</param>
    /// <param name="Problem">What went wrong, worded for the person who typed the address.</param>
    /// <param name="IsMissing">The site answered that it has no such page.</param>
    public sealed record Page(Outcome Outcome, Uri Address, string Html = "", string? Problem = null, bool IsMissing = false);

    public const string RefusedMessage = "That address can’t be used. Enter the address of a public web page, starting with https://.";

    private sealed class NotPublicException(string host) : IOException($"{host} is not a public address.");

    private const int MaxBytes = 4 * 1024 * 1024;   // recipe pages can be over 1 MB, with the recipe data near the end
    private const int MaxSecretBytes = 16 * 1024 * 1024;   // a calendar holds every event since it was made
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    // Everything that is not an ordinary public address: https://www.iana.org/assignments/iana-ipv4-special-registry
    private static readonly IPNetwork[] ReservedV4 = [.. new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24",
        "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24",
        "224.0.0.0/4", "240.0.0.0/4",
    }.Select(n => IPNetwork.Parse(n))];

    // Public IPv6 is one block, 2000::/3. These parts of it are tunnels or reserved.
    private static readonly IPNetwork PublicV6 = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork[] ReservedV6 = [.. new[] { "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20" }.Select(n => IPNetwork.Parse(n))];
    private static readonly IPNetwork Nat64 = IPNetwork.Parse("64:ff9b::/96");   // an IPv4 address in its last 4 bytes

    private readonly HttpClient _http, _untraced;
    private readonly ILogger<PublicWebReader> _logger;
    private readonly string? _testSite;

    public PublicWebReader(IConfiguration config, ILogger<PublicWebReader> logger)
    {
        _logger = logger;
        // The tests serve their recipe pages from this computer. Only this one host and port is let through.
        _testSite = config["RecipePages:TestSite"];

        _http = Client(traced: true);
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/html, application/xhtml+xml");
        _untraced = Client(traced: false);
    }

    /// <summary>For sending something to an address that is a secret. It can't lead into the home network either, and is in no trace.</summary>
    public HttpClient SecretClient => _untraced;

    private HttpClient Client(bool traced)
    {
        // Not from IHttpClientFactory: its defaults add retries, and service discovery that knows our own services' names.
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = ConnectAsync,
            UseProxy = false,      // a proxy would connect for us, past the check
            UseCookies = false,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        if (!traced) handler.ActivityHeadersPropagator = null;   // a trace has the whole address in it, and this turns tracing off
        var client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };   // ReadAsync has its own, which includes the page's content
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; MealPlannerBot/1.0; +https://mealplanner.local)");
        return client;
    }

    /// <summary>The web address someone typed, with or without https:// in front, or null when it isn't one.</summary>
    public static Uri? ParseAddress(string? typed)
    {
        typed = typed?.Trim() ?? "";
        if (typed.Length is 0 or > 2000) return null;
        if (!typed.Contains("://")) typed = $"https://{typed}";
        return Uri.TryCreate(typed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
    }

    public Task<Page> ReadAsync(Uri address, CancellationToken ct) => ReadAsync(address, secret: false, ct);

    /// <summary>
    /// Reads a file whose address is a secret, such as a private calendar. The address is in no log and no trace, and a file that
    /// is too long is refused instead of cut off.
    /// </summary>
    public Task<Page> ReadSecretAsync(Uri address, CancellationToken ct) => ReadAsync(address, secret: true, ct);

    private async Task<Page> ReadAsync(Uri address, bool secret, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            using var response = await (secret ? _untraced : _http).GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var found = response.RequestMessage?.RequestUri ?? address;
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                return new(Outcome.Failed, found, Problem: $"{found.Host} has no page at that address. Check it for typing mistakes.", IsMissing: true);
            if (!response.IsSuccessStatusCode)
                return new(Outcome.Failed, found, Problem: $"{found.Host} didn’t let Palm & Pine read that page (error {(int)response.StatusCode}).");
            if (!secret && response.Content.Headers.ContentType?.MediaType is { } type && !type.Contains("html", StringComparison.OrdinalIgnoreCase))
                return new(Outcome.Failed, found, Problem: "That address is a file, not a web page.");
            var (text, whole) = await ReadTextAsync(response.Content, secret ? MaxSecretBytes : MaxBytes, limit.Token);
            return secret && !whole ? new(Outcome.Failed, found, Problem: "That file is too big to read.") : new(Outcome.Ok, found, text);
        }
        catch (Exception ex) when (IsNotPublic(ex))
        {
            _logger.LogWarning("Refused to read {Host}: it leads to an address that is not public", address.Host);
            return new(Outcome.Refused, address, Problem: RefusedMessage);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogInformation(ex, "Could not read {Address}", secret ? address.Host : address);
            return new(Outcome.Failed, address, Problem: $"{address.Host} didn’t answer. Check the address, or try again later.");
        }
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork) return !ReservedV4.Any(n => n.Contains(address));
        if (Nat64.Contains(address)) return IsPublic(new IPAddress(address.GetAddressBytes().AsSpan(12)));
        return PublicV6.Contains(address) && !ReservedV6.Any(n => n.Contains(address));
    }

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var target = context.DnsEndPoint;
        // A typed IP address is checked as it is: the name lookup fails on some of them, such as 0.0.0.0.
        var addresses = IPAddress.TryParse(target.Host, out var ip) ? [ip] : await Dns.GetHostAddressesAsync(target.Host, ct);
        if ($"{target.Host}:{target.Port}" != _testSite) addresses = [.. addresses.Where(IsPublic)];
        if (addresses.Length == 0) throw new NotPublicException(target.Host);

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, target.Port, ct);   // the addresses just checked, not the name again
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsNotPublic(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is NotPublicException) return true;
        return false;
    }

    /// <summary>The page's text, up to the size limit. A longer page is cut off, which its recipe data usually survives.</summary>
    private static async Task<(string Text, bool Whole)> ReadTextAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var body = await content.ReadAsStreamAsync(ct);
        using var bytes = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while (bytes.Length < maxBytes && (read = await body.ReadAsync(buffer, ct)) > 0) bytes.Write(buffer, 0, read);
        return (Charset(content).GetString(bytes.GetBuffer(), 0, (int)bytes.Length), bytes.Length < maxBytes);
    }

    private static Encoding Charset(HttpContent content)
    {
        var name = content.Headers.ContentType?.CharSet?.Trim('"', ' ').ToLowerInvariant();
        return name is "iso-8859-1" or "windows-1252" or "latin1" ? Encoding.Latin1 : Encoding.UTF8;
    }

    public void Dispose()
    {
        _http.Dispose();
        _untraced.Dispose();
    }
}
