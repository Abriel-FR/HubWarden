using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Cve.Data;

/// <summary>Outcome of a database update.</summary>
public sealed record SyncResult(bool Updated, int CveCount, int KnownExploitedCount, DateTimeOffset? UpdatedAt, string? Error);

/// <summary>
/// Brings the local vulnerability database up to date from public feeds only.
/// Every request is a plain download of a whole public file: nothing about this PC
/// (software, versions, paths, IDs) is ever part of a request. Matching happens locally afterwards.
/// </summary>
public sealed class FeedSync(HttpClient http, VulnerabilityStore store, TimeProvider clock)
{
    public const string NvdFeedBase = "https://nvd.nist.gov/feeds/json/cve/2.0/";
    public const string KevUrl = "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json";
    private const int FirstYear = 2002;

    // The "modified" feed holds the last 8 days of changes; past that, yearly feeds are checked again.
    private static readonly TimeSpan ModifiedWindow = TimeSpan.FromDays(7);

    /// <summary>Hosts contacted, shown in Settings and PRIVACY.md.</summary>
    public static IReadOnlyList<string> Hosts { get; } = ["nvd.nist.gov", "www.cisa.gov"];

    public async Task<SyncResult> UpdateAsync(IProgress<(double Percent, string Status)>? progress, CancellationToken cancellationToken)
    {
        try
        {
            var now = clock.GetUtcNow();
            var last = LastUpdate;
            if (last is { } done && now - done < ModifiedWindow)
            {
                progress?.Report((10, T("Downloading recent vulnerability changes...")));
                await ImportFeedAsync("modified", cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var years = Enumerable.Range(FirstYear, now.Year - FirstYear + 1).ToList();
                for (var i = 0; i < years.Count; i++)
                {
                    progress?.Report((90.0 * i / years.Count, T("Checking vulnerabilities published in {0}...", years[i])));
                    await ImportFeedAsync(years[i].ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
                }
            }

            progress?.Report((92, T("Downloading the list of actively exploited flaws (CISA)...")));
            await ImportKnownExploitedAsync(cancellationToken).ConfigureAwait(false);
            store.LastUpdate = now;
            progress?.Report((100, T("Vulnerability database up to date.")));
            return new SyncResult(true, store.CveCount, store.KnownExploitedCount, now, null);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException or TaskCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            // Offline or a server problem: the previous database stays usable.
            return new SyncResult(false, store.CveCount, store.KnownExploitedCount, LastUpdate, e.Message);
        }
    }

    public DateTimeOffset? LastUpdate => store.LastUpdate;

    // Downloads one feed only if its published checksum changed, and saves it only if the download matches it.
    private async Task ImportFeedAsync(string name, CancellationToken cancellationToken)
    {
        var meta = await http.GetStringAsync(new Uri($"{NvdFeedBase}nvdcve-2.0-{name}.meta"), cancellationToken).ConfigureAwait(false);
        var expected = ParseMetaSha256(meta) ?? throw new InvalidDataException(T("No checksum published for the {0} feed.", name));
        var key = $"nvd:{name}";
        if (string.Equals(store.GetMeta(key), expected, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var response = await http.GetAsync(new Uri($"{NvdFeedBase}nvdcve-2.0-{name}.json.gz"), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var compressed = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (compressed.ConfigureAwait(false))
        {
            var json = new GZipStream(compressed, CompressionMode.Decompress);
            await using (json.ConfigureAwait(false))
            {
                using var hashing = new HashingStream(json);
                await store.UpsertAsync(
                    NvdFeedReader.ReadAsync(hashing, cancellationToken: cancellationToken),
                    () => hashing.Finish().Equals(expected, StringComparison.OrdinalIgnoreCase),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        store.SetMeta(key, expected);
    }

    private async Task ImportKnownExploitedAsync(CancellationToken cancellationToken)
    {
        var stream = await http.GetStreamAsync(new Uri(KevUrl), cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var catalog = await JsonSerializer.DeserializeAsync(stream, NvdJsonContext.Default.KevCatalog, cancellationToken).ConfigureAwait(false);
            var entries = (catalog?.Vulnerabilities ?? [])
                .Where(v => v.CveID?.StartsWith("CVE-", StringComparison.Ordinal) == true)
                .Select(v => (v.CveID!, v.DateAdded ?? string.Empty, string.Equals(v.KnownRansomwareCampaignUse, "Known", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (entries.Count == 0)
            {
                throw new InvalidDataException(T("The CISA list of exploited flaws is empty."));
            }

            store.ReplaceKnownExploited(entries);
        }
    }

    /// <summary>Reads "sha256:HEX" from an NVD .meta file.</summary>
    public static string? ParseMetaSha256(string meta) =>
        meta?.Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))?[7..]
            .Trim();

    /// <summary>Read-through stream that hashes what the parser reads (the .meta checksum is of the uncompressed JSON).</summary>
    private sealed class HashingStream(Stream inner) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        /// <summary>Reads anything the parser left (trailing whitespace) and returns the hex hash.</summary>
        public string Finish()
        {
            var rest = new byte[81920];
            while (Read(rest, 0, rest.Length) > 0)
            {
                // Only hashing what is left: the bytes themselves are not needed.
            }

            return Convert.ToHexString(_hash.GetHashAndReset());
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            _hash.AppendData(buffer, offset, read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            _hash.AppendData(buffer.Span[..read]);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hash.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
