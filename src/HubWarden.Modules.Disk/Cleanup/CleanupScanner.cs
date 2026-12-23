using HubWarden.Core.Modules;

namespace HubWarden.Modules.Disk.Cleanup;

/// <summary>A file or folder directly inside a clean-up folder, handled as a whole.</summary>
public sealed record CleanupItem(string Path, bool IsDirectory, long Size, long FileCount, DateTime LastChangedUtc);

/// <summary>What was found for one category. Kept = too recent, unreadable or holding a link.</summary>
public sealed record CleanupResult(CleanupCategory Category, IReadOnlyList<CleanupItem> Items, long KeptBytes)
{
    public long Size => Items.Sum(i => i.Size);

    public long FileCount => Items.Sum(i => i.FileCount);
}

/// <summary>
/// Lists what could be cleaned. Read-only: nothing is moved or deleted here.
/// When in doubt an item is kept: one recent file, one unreadable folder or one link keeps the whole folder.
/// </summary>
public static class CleanupScanner
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false, // An unreadable folder must be noticed, not skipped in silence.
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public static Task<IReadOnlyList<CleanupResult>> ScanAsync(
        IReadOnlyList<CleanupCategory> categories, DateTime nowUtc, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(categories);
        return OwnThread.RunAsync<IReadOnlyList<CleanupResult>>(
            () =>
            {
                var results = new List<CleanupResult>(categories.Count);
                foreach (var category in categories)
                {
                    progress?.Report(new ScanProgress(100.0 * results.Count / categories.Count, $"{category.Title}..."));
                    results.Add(Scan(category, nowUtc, cancellationToken));
                }

                return results;
            },
            cancellationToken);
    }

    /// <summary>Reads one item again. Null if it must be kept: call it just before cleaning, as things may have changed.</summary>
    public static CleanupItem? Inspect(string path, DateTime cutoffUtc, CancellationToken cancellationToken)
    {
        var entry = Measure(path, cancellationToken);
        return CanClean(entry, cutoffUtc) ? entry.ToItem(path) : null;
    }

    private static CleanupResult Scan(CleanupCategory category, DateTime nowUtc, CancellationToken ct)
    {
        var cutoff = nowUtc - category.MinimumAge;
        var items = new List<CleanupItem>();
        long kept = 0;
        foreach (var folder in category.Folders)
        {
            foreach (var path in List(folder))
            {
                var entry = Measure(path, ct);
                if (CanClean(entry, cutoff))
                {
                    items.Add(entry.ToItem(path));
                }
                else
                {
                    kept += entry.Size;
                }
            }
        }

        items.Sort(static (a, b) => b.Size.CompareTo(a.Size));
        return new CleanupResult(category, items, kept);
    }

    private static bool CanClean(Measurement entry, DateTime cutoffUtc) => entry.IsSafe && entry.LastChangedUtc <= cutoffUtc;

    private static string[] List(string folder)
    {
        try
        {
            // A clean-up folder that is itself a link leads somewhere else: leave it alone.
            var info = new DirectoryInfo(folder);
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0
                ? Directory.GetFileSystemEntries(folder, "*", Options)
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static Measurement Measure(string path, CancellationToken ct)
    {
        var total = new Measurement { IsSafe = true };
        try
        {
            var attributes = File.GetAttributes(path);
            total.IsDirectory = (attributes & FileAttributes.Directory) != 0;
            Add(total, total.IsDirectory ? new DirectoryInfo(path) : new FileInfo(path), ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            total.IsSafe = false;
        }

        return total;
    }

    private static void Add(Measurement total, FileSystemInfo entry, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            total.IsSafe = false; // Junction or symbolic link: never followed.
            return;
        }

        // An unpacked file keeps its old modified date, so the creation date counts too.
        total.Saw(entry.LastWriteTimeUtc);
        total.Saw(entry.CreationTimeUtc);
        if (entry is FileInfo file)
        {
            total.Size += file.Length;
            total.FileCount++;
            return;
        }

        try
        {
            foreach (var child in ((DirectoryInfo)entry).EnumerateFileSystemInfos("*", Options))
            {
                Add(total, child, ct);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            total.IsSafe = false;
        }
    }

    private sealed class Measurement
    {
        public bool IsSafe { get; set; }

        public bool IsDirectory { get; set; }

        public long Size { get; set; }

        public long FileCount { get; set; }

        public DateTime LastChangedUtc { get; private set; }

        public void Saw(DateTime utc) => LastChangedUtc = utc > LastChangedUtc ? utc : LastChangedUtc;

        public CleanupItem ToItem(string path) => new(path, IsDirectory, Size, FileCount, LastChangedUtc);
    }
}
