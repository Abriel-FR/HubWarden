using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;

namespace HubWarden.Modules.Disk.Cleanup;

/// <summary>What happened to one category. Skipped = in use, changed since the scan, or refused by Windows.</summary>
public sealed record CleanupCategoryOutcome(CleanupCategory Category, long MovedBytes, long MovedFiles, long SkippedBytes, long SkippedFiles);

/// <summary>What a whole clean-up did, type by type.</summary>
/// <param name="Cancelled">The user stopped, or refused a permanent deletion in the Windows message.</param>
public sealed record CleanupOutcome(IReadOnlyList<CleanupCategoryOutcome> Categories, bool Cancelled)
{
    public long MovedBytes => Categories.Sum(c => c.MovedBytes);

    public long MovedFiles => Categories.Sum(c => c.MovedFiles);

    public long SkippedBytes => Categories.Sum(c => c.SkippedBytes);

    public long SkippedFiles => Categories.Sum(c => c.SkippedFiles);
}

/// <summary>
/// Moves scanned items to the Recycle Bin. Each item is checked again just before its move:
/// it must sit directly in a folder of its category, and still be old enough and free of links.
/// </summary>
public static class CleanupRunner
{
    public static Task<CleanupOutcome> RunAsync(
        IReadOnlyList<CleanupResult> selected, IRecycleBinService recycleBin, DateTime nowUtc, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(recycleBin);

        // A stop between two items is a normal end: what was already moved is reported.
        return OwnThread.RunAsync(() => Run(selected, recycleBin, nowUtc, progress, cancellationToken), CancellationToken.None);
    }

    private static CleanupOutcome Run(
        IReadOnlyList<CleanupResult> selected, IRecycleBinService recycleBin, DateTime nowUtc, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        // Audit: written to the local journal before the first move (counts only, no path).
        using var timing = AppLog.Current.Time("disk", "clean up to recycle bin");
        var total = selected.Sum(r => r.Items.Count);
        var done = 0;
        var cancelled = false;
        var outcomes = new List<CleanupCategoryOutcome>();

        foreach (var result in selected)
        {
            var outcome = new CleanupCategoryOutcome(result.Category, 0, 0, 0, 0);
            foreach (var item in result.Items)
            {
                if (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                progress?.Report(new ScanProgress(100.0 * done++ / total, $"{result.Category.Title}..."));
                var move = MoveOne(result.Category, item, recycleBin, nowUtc, ct);
                if (move == RecycleOutcome.Cancelled)
                {
                    cancelled = true;
                    break;
                }

                outcome = move switch
                {
                    RecycleOutcome.Recycled => outcome with { MovedBytes = outcome.MovedBytes + item.Size, MovedFiles = outcome.MovedFiles + item.FileCount },
                    RecycleOutcome.NotFound => outcome, // Already gone: nothing to report.
                    _ => outcome with { SkippedBytes = outcome.SkippedBytes + item.Size, SkippedFiles = outcome.SkippedFiles + item.FileCount },
                };
            }

            outcomes.Add(outcome);
            if (cancelled)
            {
                break;
            }
        }

        var all = new CleanupOutcome(outcomes, cancelled);
        timing.Details = $"files={all.MovedFiles} skipped={all.SkippedFiles} cancelled={cancelled}";
        return all;
    }

    private static RecycleOutcome MoveOne(CleanupCategory category, CleanupItem item, IRecycleBinService recycleBin, DateTime nowUtc, CancellationToken ct)
    {
        if (!IsDirectlyIn(category, item.Path))
        {
            return RecycleOutcome.Failed;
        }

        try
        {
            if (!Path.Exists(item.Path))
            {
                return RecycleOutcome.NotFound;
            }

            return CleanupScanner.Inspect(item.Path, nowUtc - category.MinimumAge, ct) is null
                ? RecycleOutcome.Failed
                : recycleBin.Move(item.Path);
        }
        catch (OperationCanceledException)
        {
            return RecycleOutcome.Cancelled;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return RecycleOutcome.Failed;
        }
    }

    /// <summary>The parent must be one of the category's folders, and not have become a link since the scan.</summary>
    private static bool IsDirectlyIn(CleanupCategory category, string path)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);
        return string.Equals(full, path, StringComparison.Ordinal)
            && category.Folders.Any(f => string.Equals(Path.GetFullPath(f), parent, StringComparison.OrdinalIgnoreCase))
            && (new DirectoryInfo(parent!).Attributes & FileAttributes.ReparsePoint) == 0;
    }
}
