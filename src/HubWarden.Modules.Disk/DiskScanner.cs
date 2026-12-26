using System.Diagnostics;
using System.IO.Enumeration;
using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

/// <summary>
/// Builds the size tree of a drive or folder, without admin rights.
/// Folders are read in parallel near the top of the tree; junctions and symbolic
/// links are not followed (no double counting, no loops); unreadable folders are skipped.
/// </summary>
public static class DiskScanner
{
    // OneDrive "online-only" files: listed with their full size but not stored locally.
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes NotStoredLocally = FileAttributes.Offline | RecallOnDataAccess;
    private const int ParallelDepth = 3;
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(200);

    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0, // Hidden and system files take space too.
        ReturnSpecialDirectories = false,
    };

    /// <summary>Label of the synthetic entry for space the scan could not see.</summary>
    public static string UnreadableLabel => T("Unreadable without admin rights or reserved by Windows");

    /// <summary>Scans <paramref name="root"/> on a background thread and returns its size tree.</summary>
    /// <param name="root">Drive root (e.g. "C:\") or folder to scan.</param>
    /// <param name="expectedBytes">Used space of the drive when scanning a whole drive, to report a percentage and add the unreadable entry; null for a folder.</param>
    public static Task<DiskNode> ScanAsync(string root, long? expectedBytes, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException(T("Folder not found: {0}", fullRoot));
        }

        return Task.Run(() => Scan(fullRoot, expectedBytes, progress, cancellationToken), cancellationToken);
    }

    private static DiskNode Scan(string fullRoot, long? expectedBytes, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var state = new ScanState(expectedBytes, progress);
        var rootNode = new DiskNode(fullRoot, null, isDirectory: true) { LastWriteUtc = Directory.GetLastWriteTimeUtc(fullRoot) };
        ScanDirectory(rootNode, fullRoot, 0, state, ct);

        if (expectedBytes is { } expected && expected - rootNode.Size > expected / 200)
        {
            AddUnreadable(rootNode, expected - rootNode.Size);
        }

        progress?.Report(new ScanProgress(100, T("{0:N0} files, {1}.", state.Files, ByteSize.Format(rootNode.Size))));
        return rootNode;
    }

    private static void AddUnreadable(DiskNode root, long bytes)
    {
        var node = new DiskNode(UnreadableLabel, root, isDirectory: false) { IsVirtual = true, Size = bytes };
        root.Children = root.Children.Append(node).OrderByDescending(c => c.Size).ToArray();
        root.Size += bytes;
    }

    private static void ScanDirectory(DiskNode node, string path, int depth, ScanState state, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var children = new List<DiskNode>();
        var subdirs = new List<(DiskNode Node, string Path)>();

        try
        {
            var entries = new FileSystemEnumerable<Entry>(path, static (ref FileSystemEntry e) => new Entry(
                e.FileName.ToString(), e.IsDirectory, e.Length, e.LastWriteTimeUtc.UtcDateTime, e.Attributes), Options);

            foreach (var e in entries)
            {
                if (e.IsDirectory)
                {
                    var dir = new DiskNode(e.Name, node, isDirectory: true) { LastWriteUtc = e.LastWriteUtc };
                    children.Add(dir);
                    if ((e.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        subdirs.Add((dir, Path.Join(path, e.Name)));
                    }

                    continue;
                }

                var size = (e.Attributes & NotStoredLocally) != 0 ? 0 : e.Length;
                children.Add(new DiskNode(e.Name, node, isDirectory: false) { Size = size, FileCount = 1, LastWriteUtc = e.LastWriteUtc });
                state.AddFile(size, path);
            }
        }
        catch (IOException)
        {
            // Folder vanished or device error: keep what was read.
        }
        catch (UnauthorizedAccessException)
        {
            // No access (system folder without admin rights): counted in the "unreadable" entry.
        }

        if (depth < ParallelDepth && subdirs.Count > 1)
        {
            Parallel.ForEach(subdirs, new ParallelOptions { CancellationToken = ct }, s => ScanDirectory(s.Node, s.Path, depth + 1, state, ct));
        }
        else
        {
            foreach (var s in subdirs)
            {
                ScanDirectory(s.Node, s.Path, depth + 1, state, ct);
            }
        }

        long total = 0, files = 0;
        var latest = node.LastWriteUtc;
        foreach (var c in children)
        {
            total += c.Size;
            files += c.FileCount;
            if (c.LastWriteUtc > latest)
            {
                latest = c.LastWriteUtc;
            }
        }

        children.Sort(static (a, b) => b.Size.CompareTo(a.Size));
        node.Children = children.ToArray();
        node.Size = total;
        node.FileCount = files;
        node.LastWriteUtc = latest;
    }

    private readonly record struct Entry(string Name, bool IsDirectory, long Length, DateTime LastWriteUtc, FileAttributes Attributes);

    private sealed class ScanState(long? expectedBytes, IProgress<ScanProgress>? progress)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _files;
        private long _bytes;
        private long _nextReportTicks;

        public long Files => Interlocked.Read(ref _files);

        public void AddFile(long size, string folder)
        {
            var files = Interlocked.Increment(ref _files);
            var bytes = Interlocked.Add(ref _bytes, size);
            if (progress is null || (files & 0xFF) != 0)
            {
                return;
            }

            var now = _clock.Elapsed.Ticks;
            var next = Interlocked.Read(ref _nextReportTicks);
            if (now < next || Interlocked.CompareExchange(ref _nextReportTicks, now + ReportInterval.Ticks, next) != next)
            {
                return;
            }

            var percent = expectedBytes is > 0 ? Math.Min(99, 100.0 * bytes / expectedBytes.Value) : -1;
            progress.Report(new ScanProgress(percent, T("{0:N0} files, {1} - {2}", files, ByteSize.Format(bytes), folder)));
        }
    }
}
