using System.Buffers;
using System.Text.Json;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Cve.Data;

/// <summary>
/// Streams an NVD JSON 2.0 feed ({"vulnerabilities":[{"cve":{...}}, ...]}) one CVE at a time,
/// so a 100+ MB yearly feed never sits whole in memory.
/// </summary>
public static class NvdFeedReader
{
    private const string Windows = "microsoft:windows";

    public static async IAsyncEnumerable<CveRecord> ReadAsync(
        Stream json,
        int bufferSize = 1 << 20,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            var length = 0;
            var eof = false;
            var state = new JsonReaderState();
            var inArray = false;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!eof && length < buffer.Length)
                {
                    var read = await json.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                    length += read;
                    eof = read == 0;
                }

                var (consumed, items, done) = Scan(buffer.AsSpan(0, length), eof, ref state, ref inArray);
                foreach (var item in items)
                {
                    yield return item;
                }

                if (done)
                {
                    yield break;
                }

                if (consumed == 0 && length == buffer.Length)
                {
                    // One CVE larger than the buffer: grow it.
                    var bigger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    buffer.AsSpan(0, length).CopyTo(bigger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = bigger;
                    continue;
                }

                buffer.AsSpan(consumed, length - consumed).CopyTo(buffer);
                length -= consumed;
                if (eof && consumed == 0)
                {
                    throw new JsonException(T("The vulnerability feed ended unexpectedly."));
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // Reads as many whole items as the buffer holds. Returns the bytes consumed.
    private static (int Consumed, List<CveRecord> Items, bool Done) Scan(ReadOnlySpan<byte> data, bool final, ref JsonReaderState state, ref bool inArray)
    {
        var items = new List<CveRecord>();
        var reader = new Utf8JsonReader(data, final, state);
        var consumed = 0;
        while (true)
        {
            if (!inArray)
            {
                if (!reader.Read())
                {
                    break;
                }

                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && reader.ValueTextEquals("vulnerabilities"u8))
                {
                    if (!reader.Read())
                    {
                        break;
                    }

                    inArray = reader.TokenType == JsonTokenType.StartArray;
                }

                consumed = (int)reader.BytesConsumed;
                state = reader.CurrentState;
                continue;
            }

            if (!reader.Read())
            {
                break;
            }

            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return ((int)reader.BytesConsumed, items, true);
            }

            var start = (int)reader.TokenStartIndex;
            if (!reader.TrySkip())
            {
                // Incomplete item: the saved state and position stay those of the last whole item.
                break;
            }

            var item = JsonSerializer.Deserialize(data[start..(int)reader.BytesConsumed], NvdJsonContext.Default.NvdItem);
            if (item?.Cve is { } cve && Convert(cve) is { } record)
            {
                items.Add(record);
            }

            consumed = (int)reader.BytesConsumed;
            state = reader.CurrentState;
        }

        if (!inArray && final)
        {
            return (consumed, items, true);
        }

        return (consumed, items, false);
    }

    internal static CveRecord? Convert(NvdCve cve)
    {
        if (string.IsNullOrEmpty(cve.Id))
        {
            return null;
        }

        var rejected = string.Equals(cve.VulnStatus, "Rejected", StringComparison.OrdinalIgnoreCase);
        var score = BestScore(cve.Metrics);
        return new CveRecord(
            cve.Id,
            new DateTimeOffset(DateTime.SpecifyKind(cve.Published ?? default, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(cve.LastModified ?? default, DateTimeKind.Utc)),
            score,
            SeverityOf(score),
            cve.Descriptions?.FirstOrDefault(d => d.Lang == "en")?.Value ?? string.Empty,
            rejected,
            rejected ? [] : Affected(cve.Configurations));
    }

    /// <summary>Newest CVSS version first, NVD's own ("Primary") score preferred.</summary>
    private static double? BestScore(NvdMetrics? metrics)
    {
        if (metrics is null)
        {
            return null;
        }

        return new[] { metrics.CvssMetricV40, metrics.CvssMetricV31, metrics.CvssMetricV30, metrics.CvssMetricV2 }
            .Where(list => list is { Count: > 0 })
            .Select(list => (list!.FirstOrDefault(m => m.Type == "Primary") ?? list![0]).CvssData?.BaseScore)
            .FirstOrDefault(score => score is not null);
    }

    /// <summary>CVSS severity bands (same for v3 and v4).</summary>
    public static string SeverityOf(double? score) => score switch
    {
        null => "Unknown",
        >= 9.0 => "Critical",
        >= 7.0 => "High",
        >= 4.0 => "Medium",
        > 0 => "Low",
        _ => "None",
    };

    // Keeps the vulnerable applications ("a" CPEs). A configuration that only runs on a
    // non-Windows platform (e.g. "app on macOS") cannot affect this PC and is skipped.
    private static List<AffectedRange> Affected(IReadOnlyList<NvdConfiguration>? configurations)
    {
        var result = new List<AffectedRange>();
        foreach (var configuration in configurations ?? [])
        {
            if (configuration.Negate == true)
            {
                continue;
            }

            var nodes = configuration.Nodes ?? [];
            var platforms = nodes
                .SelectMany(n => n.CpeMatch ?? [])
                .Where(m => !m.Vulnerable)
                .Select(m => CpeName.Parse(m.Criteria))
                .Where(c => c is { Part: 'o' })
                .ToList();
            if (string.Equals(configuration.Operator, "AND", StringComparison.OrdinalIgnoreCase)
                && platforms.Count > 0
                && !platforms.Any(p => $"{p!.Vendor}:{p.Product}".StartsWith(Windows, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.AddRange(nodes
                .Where(n => n.Negate != true)
                .SelectMany(n => n.CpeMatch ?? [])
                .Where(m => m.Vulnerable)
                .Select(m => (Match: m, Cpe: CpeName.Parse(m.Criteria)))
                .Where(p => p.Cpe is { Part: 'a', CanRunOnWindows: true })
                .Select(p => new AffectedRange(
                    p.Cpe!.Vendor,
                    p.Cpe.Product,
                    p.Cpe.Version,
                    p.Match.VersionStartIncluding ?? string.Empty,
                    p.Match.VersionStartExcluding ?? string.Empty,
                    p.Match.VersionEndIncluding ?? string.Empty,
                    p.Match.VersionEndExcluding ?? string.Empty)));
        }

        return DropBareWildcards(result);
    }

    /// <summary>
    /// Old NVD entries often list a bare "*" (every version, no bound) next to the real versions or range
    /// of the same product, e.g. CVE-2012-2028 for Photoshop. When a product has a precise entry, the bare one
    /// is noise that would flag every later release; it is kept only when it is the product's sole entry.
    /// </summary>
    public static List<AffectedRange> DropBareWildcards(List<AffectedRange> ranges)
    {
        static bool IsBare(AffectedRange r) => r.Version == "*"
            && r.StartIncluding.Length + r.StartExcluding.Length + r.EndIncluding.Length + r.EndExcluding.Length == 0;
        static string Key(AffectedRange r) => r.Vendor.ToUpperInvariant() + ":" + r.Product.ToUpperInvariant();

        var precise = ranges.Where(r => !IsBare(r)).Select(Key).ToHashSet(StringComparer.Ordinal);
        return [.. ranges.Where(r => !IsBare(r) || !precise.Contains(Key(r))).Distinct()];
    }
}
