using System.Globalization;
using System.Net;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Core.Network;

/// <summary>A site HubWarden may download from, and why (shown in Settings as is).</summary>
public sealed record AllowedDomain(string Host, string Purpose);

/// <summary>Thrown instead of any download while Offline mode is on.</summary>
public sealed class OfflineModeException()
    : HttpRequestException(T("Offline mode is on (Settings > Privacy and network), so nothing was downloaded."));

/// <summary>
/// The single door to the network for HubWarden's own downloads (ST-02).
/// Every request goes through <see cref="CreateHandler"/>: it is refused while Offline mode is on,
/// refused if the site is not in <see cref="Domains"/> (the list shown in Settings is the list enforced),
/// and written to a local download log. Requests are plain GETs of public files: nothing about the PC is sent.
/// </summary>
public static class NetworkPolicy
{
    /// <summary>Sites contacted directly by HubWarden. Windows Update and winget are run by Windows itself.</summary>
    public static IReadOnlyList<AllowedDomain> Domains =>
    [
        new("nvd.nist.gov", T("Vulnerability lists (NVD)")),
        new("www.cisa.gov", T("Actively exploited flaws (CISA KEV)")),
        new("api.github.com", T("New HubWarden version")),
        new("github.com", T("HubWarden installer")),
        new("release-assets.githubusercontent.com", T("HubWarden installer (GitHub storage)")),
        new("objects.githubusercontent.com", T("HubWarden installer (GitHub storage)")),
    ];

    /// <summary>Reads the Offline mode setting; set once at start-up.</summary>
    public static Func<bool> IsOffline { get; set; } = static () => false;

    /// <summary>Where the download log is written (folder of the app logs, never sent anywhere).</summary>
    public static string? LogPath { get; set; }

    /// <summary>The log is cut back to its most recent lines past this size.</summary>
    public const int MaxLogBytes = 256 * 1024;

    private static readonly Lock LogLock = new();

    public static bool IsAllowed(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo)
            && Domains.Any(d => string.Equals(d.Host, uri.IdnHost, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// HTTP handler for every HubWarden client. Redirects are followed one by one here, so each hop
    /// is checked against the list too (GitHub sends installer downloads to its storage site).
    /// </summary>
    public static HttpMessageHandler CreateHandler() =>
        CreateHandler(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All });

    /// <summary>Same gate around another handler (tests). The inner handler must not follow redirects itself.</summary>
    public static HttpMessageHandler CreateHandler(HttpMessageHandler inner) => new GateHandler(inner);

    internal static void Log(string line)
    {
        if (LogPath is not { } path)
        {
            return;
        }

        lock (LogLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, line + Environment.NewLine);
                if (new FileInfo(path).Length > MaxLogBytes)
                {
                    var lines = File.ReadAllLines(path);
                    File.WriteAllLines(path, lines[(lines.Length / 2)..]);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The log is a convenience: a download never fails because of it.
            }
        }
    }

    private sealed class GateHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private const int MaxRedirects = 5;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Requests made here for redirect hops are ours to dispose; the caller's own request is not.
            using var hops = new HopRequests();
            return await FollowAsync(request, hops.Replace, cancellationToken).ConfigureAwait(false);
        }

        private async Task<HttpResponseMessage> FollowAsync(HttpRequestMessage request, Action<HttpRequestMessage> track, CancellationToken cancellationToken)
        {
            for (var hop = 0; ; hop++)
            {
                var uri = request.RequestUri ?? throw new InvalidOperationException("No address.");
                if (IsOffline())
                {
                    Write(uri, "blocked: offline mode");
                    throw new OfflineModeException();
                }

                if (!IsAllowed(uri))
                {
                    Write(uri, "blocked: site not in the list");
                    throw new HttpRequestException(T("HubWarden refused to contact {0}: it is not in its list of sites.", uri.IdnHost));
                }

                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                Write(uri, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
                {
                    return response;
                }

                response.Dispose();
                if (hop >= MaxRedirects)
                {
                    throw new HttpRequestException("Too many redirects.");
                }

                var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                var copy = new HttpRequestMessage(HttpMethod.Get, next);
                track(copy);
                foreach (var header in request.Headers.Where(h => !h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)))
                {
                    copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                request = copy;
            }
        }

        // Holds the latest request made for a redirect hop and disposes the one before it.
        private sealed class HopRequests : IDisposable
        {
            private HttpRequestMessage? _current;

            public void Replace(HttpRequestMessage next)
            {
                _current?.Dispose();
                _current = next;
            }

            public void Dispose() => _current?.Dispose();
        }

        private static bool IsRedirect(HttpStatusCode code) =>
            code is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

        // Host and path only: the query string is dropped, and nothing else is known about the request.
        private static void Write(Uri uri, string outcome) =>
            Log(string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}  {uri.IdnHost}{uri.AbsolutePath}  {outcome}"));
    }
}
