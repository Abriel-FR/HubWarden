using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Modules.Disk.Cleanup;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>What a tidy-up, or its undo, really did.</summary>
/// <param name="Skipped">Left where they are: open, changed since, or place taken.</param>
/// <param name="NotTried">Not looked at, because it stopped before.</param>
/// <param name="DeniedFolder">Folder that Windows or an antivirus protects: everything stopped there.</param>
/// <param name="Journal">File to undo with, or null if nothing was moved.</param>
public sealed record TidyOutcome(int Moved, int Recycled, int Skipped, int NotTried, string? DeniedFolder, string? Journal);

/// <summary>
/// Moves the files the user accepted, and puts them back. Each file is checked again just before its move and written
/// to the journal first. The first refusal stops everything: a folder protected against ransomware is not to be insisted on.
/// </summary>
public static class TidyRunner
{
    private const int MaxSameNames = 99;

    public static Task<TidyOutcome> RunAsync(
        IReadOnlyList<TidyMove> moves, TidyJournal journal, IFileMoveService files, IRecycleBinService recycleBin, DateTime nowUtc,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(journal);

        // A stop between two files is a normal end: what was already moved is reported.
        return OwnThread.RunAsync(() => Run(moves, journal, files, recycleBin, nowUtc, progress, cancellationToken), CancellationToken.None);
    }

    /// <summary>Puts the files of a tidy-up back. A file changed since, or whose old place is taken, stays where it is.</summary>
    public static Task<TidyOutcome> UndoAsync(TidyRun run, IFileMoveService files, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        return OwnThread.RunAsync(() => Undo(run, files, progress, cancellationToken), CancellationToken.None);
    }

    /// <summary>Files of a tidy-up that are still where it put them, unchanged.</summary>
    public static int CountUndoable(TidyRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.IsUndone ? 0 : run.Moves.Count(CanUndo);
    }

    private static TidyOutcome Run(
        IReadOnlyList<TidyMove> moves, TidyJournal journal, IFileMoveService files, IRecycleBinService recycleBin, DateTime nowUtc,
        IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        // Counts only in the log, no path.
        using var timing = AppLog.Current.Time("disk", "tidy up files");
        using var writer = journal.Begin(nowUtc);
        int moved = 0, recycled = 0, skipped = 0, done = 0;
        string? denied = null;
        foreach (var move in moves)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            progress?.Report(new ScanProgress(100.0 * done / moves.Count, Path.GetFileName(move.Path)));
            if (move.Folder is null)
            {
                var outcome = Recycle(move, writer, recycleBin);
                if (outcome == RecycleOutcome.Cancelled)
                {
                    break;
                }

                (recycled, skipped) = outcome == RecycleOutcome.Recycled ? (recycled + 1, skipped) : (recycled, skipped + 1);
            }
            else
            {
                var outcome = MoveOne(move, move.Folder, writer, files);
                if (outcome == FileMoveOutcome.AccessDenied)
                {
                    denied = move.Folder;
                    break;
                }

                (moved, skipped) = outcome == FileMoveOutcome.Moved ? (moved + 1, skipped) : (moved, skipped + 1);
            }

            done++;
        }

        timing.Details = $"moved={moved} recycled={recycled} skipped={skipped} denied={denied is not null}";
        return new TidyOutcome(moved, recycled, skipped, moves.Count - done, denied, moved > 0 ? writer.File : null);
    }

    private static RecycleOutcome Recycle(TidyMove move, TidyJournal.Writer writer, IRecycleBinService recycleBin)
    {
        if (Unchanged(move) is not { } file)
        {
            return RecycleOutcome.Failed;
        }

        writer.Add(new TidyEntry(move.Path, null, file.Length, file.LastWriteTimeUtc));
        return recycleBin.Move(move.Path);
    }

    private static FileMoveOutcome MoveOne(TidyMove move, string folder, TidyJournal.Writer writer, IFileMoveService files)
    {
        if (Unchanged(move) is not { } file)
        {
            return FileMoveOutcome.Failed;
        }

        try
        {
            CreateFolder(folder, writer);
            if (new DirectoryInfo(folder).LinkTarget is not null)
            {
                return FileMoveOutcome.Failed; // Became a link since the plan: it leads somewhere else.
            }
        }
        catch (UnauthorizedAccessException)
        {
            return FileMoveOutcome.AccessDenied;
        }
        catch (IOException)
        {
            return FileMoveOutcome.Failed;
        }

        var name = Path.GetFileNameWithoutExtension(move.Path);
        var extension = Path.GetExtension(move.Path);
        for (var i = 1; i <= MaxSameNames; i++)
        {
            var target = Path.Join(folder, i == 1 ? name + extension : $"{name} ({i}){extension}");
            if (Path.Exists(target))
            {
                continue;
            }

            writer.Add(new TidyEntry(move.Path, target, file.Length, file.LastWriteTimeUtc));
            var outcome = files.Move(move.Path, target);
            if (outcome != FileMoveOutcome.NameTaken)
            {
                return outcome;
            }
        }

        return FileMoveOutcome.NameTaken;
    }

    /// <summary>The file as the user saw it in the plan, or null if it changed, disappeared or became a link.</summary>
    private static FileInfo? Unchanged(TidyMove move)
    {
        try
        {
            var file = new FileInfo(move.Path);
            var changed = file.LastWriteTimeUtc > file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc;
            return file.Exists && file.LinkTarget is null && file.Length == move.Size && changed == move.ChangedUtc ? file : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Creates the missing levels one by one, each written first, so that undo can remove the ones left empty.</summary>
    private static void CreateFolder(string folder, TidyJournal.Writer writer)
    {
        var missing = new Stack<string>();
        for (var at = folder; at is not null && !Directory.Exists(at); at = Path.GetDirectoryName(at))
        {
            missing.Push(at);
        }

        foreach (var level in missing)
        {
            writer.Add(new TidyEntry(null, null, 0, default, level));
            Directory.CreateDirectory(level);
        }
    }

    private static TidyOutcome Undo(TidyRun run, IFileMoveService files, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        using var timing = AppLog.Current.Time("disk", "undo tidy up");
        var moves = run.IsUndone ? [] : run.Moves.Reverse().ToList();
        int moved = 0, skipped = 0, done = 0;
        string? denied = null;
        foreach (var entry in moves)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            progress?.Report(new ScanProgress(100.0 * done / moves.Count, Path.GetFileName(entry.From!)));
            if (File.Exists(entry.From) && !File.Exists(entry.To))
            {
                done++; // Never moved, or already put back.
                continue;
            }

            var outcome = PutBack(entry, files);
            if (outcome == FileMoveOutcome.AccessDenied)
            {
                denied = Path.GetDirectoryName(entry.From);
                break;
            }

            (moved, skipped) = outcome == FileMoveOutcome.Moved ? (moved + 1, skipped) : (moved, skipped + 1);
            done++;
        }

        foreach (var folder in run.Entries.Select(e => e.CreatedFolder).OfType<string>().Reverse())
        {
            RemoveIfEmpty(folder);
        }

        // Files left behind on purpose do not keep it open; a stop or a file in use does.
        if (done == moves.Count && !run.IsUndone && !run.Moves.Any(CanUndo))
        {
            MarkUndone(run.File);
        }

        timing.Details = $"moved={moved} skipped={skipped} denied={denied is not null}";
        return new TidyOutcome(moved, 0, skipped, moves.Count - done, denied, null);
    }

    private static FileMoveOutcome PutBack(TidyEntry entry, IFileMoveService files)
    {
        if (!CanUndo(entry))
        {
            return FileMoveOutcome.Failed;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(entry.From!)!);
        }
        catch (UnauthorizedAccessException)
        {
            return FileMoveOutcome.AccessDenied;
        }
        catch (IOException)
        {
            return FileMoveOutcome.Failed;
        }

        return files.Move(entry.To!, entry.From!);
    }

    private static bool CanUndo(TidyEntry entry)
    {
        try
        {
            var file = new FileInfo(entry.To!);
            return file.Exists && file.LinkTarget is null && file.Length == entry.Size && file.LastWriteTimeUtc == entry.ChangedUtc && !Path.Exists(entry.From);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void RemoveIfEmpty(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: false); // Refused by Windows if anything is inside.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not empty, or already gone.
        }
    }

    private static void MarkUndone(string file)
    {
        try
        {
            using var writer = new TidyJournal.Writer(file);
            writer.Add(new TidyEntry(null, null, 0, default, Undone: true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The files themselves show that there is nothing left to undo.
        }
    }
}
