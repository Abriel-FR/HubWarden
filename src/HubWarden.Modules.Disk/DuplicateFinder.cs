using System.IO.Enumeration;
using System.Security.Cryptography;
using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

public sealed record DuplicateFile(string Path, DateTime LastWriteUtc);

/// <summary>Files with the same size and the same SHA-256 content.</summary>
public sealed record DuplicateGroup(long Size, string Hash, IReadOnlyList<DuplicateFile> Files)
{
    /// <summary>Space freed by keeping a single copy.</summary>
    public long WastedBytes => Size * (Files.Count - 1);
}

/// <summary>
/// Finds identical files in a folder: same size first (free), then a hash of the
/// first 64 KB, then a full SHA-256 only for files still matching. Read-only, all local.
/// </summary>
public static class DuplicateFinder
{
    private const int PartialBytes = 64 * 1024;
    private const FileAttributes Skipped = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System | (FileAttributes)0x00400000 | (FileAttributes)0x00040000;

    public static Task<IReadOnlyList<DuplicateGroup>> FindAsync(string root, long minSize, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException(T("Folder not found: {0}", fullRoot));
        }

        return Task.Run<IReadOnlyList<DuplicateGroup>>(() => Find(fullRoot, Math.Max(1, minSize), progress, cancellationToken), cancellationToken);
    }

    private static List<DuplicateGroup> Find(string root, long minSize, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        // 1) List files by size. Cloud-only (OneDrive) files are skipped: reading them would download them.
        progress?.Report(new ScanProgress(-1, T("Listing files...")));
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var files = new FileSystemEnumerable<DuplicateFile>(root, static (ref FileSystemEntry e) => new DuplicateFile(e.ToFullPath(), e.LastWriteTimeUtc.UtcDateTime), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && e.Length >= minSize && (e.Attributes & Skipped) == 0,
            ShouldRecursePredicate = static (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };

        var bySize = new Dictionary<long, List<DuplicateFile>>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            long length;
            try
            {
                length = new FileInfo(f.Path).Length;
            }
            catch (IOException)
            {
                continue; // Deleted meanwhile.
            }

            if (!bySize.TryGetValue(length, out var list))
            {
                bySize[length] = list = [];
            }

            list.Add(f);
        }

        var candidates = bySize.Where(kv => kv.Value.Count > 1).ToList();
        long totalBytes = candidates.Sum(kv => kv.Key * kv.Value.Count);
        long doneBytes = 0;
        var groups = new List<DuplicateGroup>();

        // 2) Partial hash, then 3) full hash on what still matches.
        foreach (var (size, sameSize) in candidates)
        {
            foreach (var partialGroup in GroupByHash(sameSize, PartialBytes, ct).Where(g => g.Value.Count > 1))
            {
                var full = size <= PartialBytes
                    ? [partialGroup]
                    : GroupByHash(partialGroup.Value, long.MaxValue, ct).Where(g => g.Value.Count > 1).ToList();
                groups.AddRange(full.Select(g => new DuplicateGroup(size, g.Key, g.Value.OrderBy(f => f.LastWriteUtc).ToList())));
            }

            doneBytes += size * sameSize.Count;
            progress?.Report(new ScanProgress(totalBytes > 0 ? 100.0 * doneBytes / totalBytes : 100, T("Comparing files... {0} duplicate group(s) so far.", groups.Count)));
        }

        return groups.OrderByDescending(g => g.WastedBytes).ToList();
    }

    private static Dictionary<string, List<DuplicateFile>> GroupByHash(List<DuplicateFile> files, long maxBytes, CancellationToken ct)
    {
        var result = new Dictionary<string, List<DuplicateFile>>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var hash = TryHash(f.Path, maxBytes, ct);
            if (hash is null)
            {
                continue;
            }

            if (!result.TryGetValue(hash, out var list))
            {
                result[hash] = list = [];
            }

            list.Add(f);
        }

        return result;
    }

    private static string? TryHash(string path, long maxBytes, CancellationToken ct)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 16];
            long read = 0;
            int n;
            while (read < maxBytes && (n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, maxBytes - read))) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, n);
                read += n;
            }

            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // Locked or unreadable file: left out of the results.
        }
    }
}
