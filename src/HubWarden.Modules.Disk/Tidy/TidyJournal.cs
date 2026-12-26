using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>One line of a journal: a file about to be moved, a folder about to be created, or the note that all was put back.</summary>
/// <param name="To">New path of the file. Null for the Recycle Bin, which has its own restore.</param>
/// <param name="ChangedUtc">Modified date of the file, to recognise it later.</param>
public sealed record TidyEntry(string? From, string? To, long Size, DateTime ChangedUtc, string? CreatedFolder = null, bool Undone = false);

/// <summary>What one tidy-up did, as written on this PC.</summary>
public sealed record TidyRun(string File, DateTime StartedUtc, IReadOnlyList<TidyEntry> Entries)
{
    /// <summary>Files that can be put back. A new try for the same file replaces the earlier one.</summary>
    public IReadOnlyList<TidyEntry> Moves => [.. Entries.Where(e => e is { From: not null, To: not null }).GroupBy(e => e.From, StringComparer.Ordinal).Select(g => g.Last())];

    public bool IsUndone => Entries.Any(e => e.Undone);
}

/// <summary>
/// The list of moves, one small file per tidy-up, kept only on this PC. Each move is written to the disk before it is done:
/// whatever happens to the app or the PC, nothing moves without a trace. What really happened is read from the files themselves.
/// </summary>
public sealed class TidyJournal(string folder)
{
    private const int KeptRuns = 50;
    private const string NameFormat = "yyyyMMdd-HHmmss-fff";

    public static string DefaultFolder => Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubWarden", "tidy");

    /// <summary>Starts the journal of a new tidy-up. Throws if it cannot be written: then nothing may be moved.</summary>
    public Writer Begin(DateTime nowUtc)
    {
        Directory.CreateDirectory(folder);
        foreach (var old in Files().Skip(KeptRuns - 1))
        {
            TryDelete(old);
        }

        return new Writer(Path.Join(folder, nowUtc.ToString(NameFormat, CultureInfo.InvariantCulture) + ".jsonl"));
    }

    /// <summary>Earlier tidy-ups, the latest first. A damaged file or line is left out.</summary>
    public IReadOnlyList<TidyRun> Read()
    {
        var runs = new List<TidyRun>();
        foreach (var file in Files())
        {
            if (Load(file) is { Entries.Count: > 0 } run)
            {
                runs.Add(run);
            }
        }

        return runs;
    }

    public static TidyRun? Load(string file)
    {
        if (!DateTime.TryParseExact(
            Path.GetFileNameWithoutExtension(file), NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var started))
        {
            return null;
        }

        try
        {
            // The list can still be open for writing: Windows then refuses a reader that does not share that right.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var entries = new List<TidyEntry>();
            while (reader.ReadLine() is { } line)
            {
                if (Parse(line) is { } entry)
                {
                    entries.Add(entry);
                }
            }

            return new TidyRun(file, started, entries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string[] Files()
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "*.jsonl").OrderByDescending(f => f, StringComparer.Ordinal)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Tried again next time.
        }
    }

    private static TidyEntry? Parse(string line)
    {
        try
        {
            var entry = JsonSerializer.Deserialize(line, TidyJsonContext.Default.TidyEntry);
            string?[] paths = [entry?.From, entry?.To, entry?.CreatedFolder];
            return paths.All(p => p is null || Path.IsPathFullyQualified(p)) ? entry : null;
        }
        catch (JsonException)
        {
            return null; // Line cut by a power loss.
        }
    }

    public sealed class Writer : IDisposable
    {
        private readonly FileStream _stream;

        public Writer(string file)
        {
            File = file;
            _stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read);
        }

        public string File { get; }

        /// <summary>Returns once the line is really on the disk.</summary>
        public void Add(TidyEntry entry)
        {
            _stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, TidyJsonContext.Default.TidyEntry) + "\n"));
            _stream.Flush(flushToDisk: true);
        }

        public void Dispose() => _stream.Dispose();
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(TidyEntry))]
internal sealed partial class TidyJsonContext : JsonSerializerContext;
