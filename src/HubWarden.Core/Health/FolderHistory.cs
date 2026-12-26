using System.Text.Json;
using System.Text.Json.Serialization;

namespace HubWarden.Core.Health;

/// <summary>Largest folders of one drive, from its last full scan in the Storage tab or on the home page.</summary>
public sealed record DriveFolders(string Root, DateTimeOffset CheckedAt, IReadOnlyList<FolderSize> Folders);

/// <summary>
/// Last largest folders per drive, kept in %LOCALAPPDATA%\HubWarden\folders.json so the home page can list
/// the other drives without scanning them again. A missing or damaged file just means "no history".
/// </summary>
public static class FolderHistory
{
    public const int FoldersPerDrive = 10;

    public static string DefaultPath => Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubWarden", "folders.json");

    public static IReadOnlyList<DriveFolders> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return [];
            }

            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, FolderHistoryJsonContext.Default.ListDriveFolders) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Replaces the entry of that drive (same root, case ignored) and keeps the others.</summary>
    public static void Record(string path, DriveFolders drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        var all = Load(path)
            .Where(d => !SameDrive(d.Root, drive.Root))
            .Append(drive with { Folders = drive.Folders.OrderByDescending(f => f.Bytes).Take(FoldersPerDrive).ToList() })
            .OrderBy(d => d.Root, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(all, FolderHistoryJsonContext.Default.ListDriveFolders));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// The largest folders across drives: <paramref name="current"/> (the fresh system drive) wins over the
    /// history entry of the same drive; then the biggest first.
    /// </summary>
    public static IReadOnlyList<FolderSize> Merge(DiskHealth? current, IReadOnlyList<DriveFolders> history, int limit = FoldersPerDrive)
    {
        ArgumentNullException.ThrowIfNull(history);
        var folders = new List<FolderSize>();
        if (current is not null)
        {
            folders.AddRange(current.TopFolders);
        }

        foreach (var drive in history)
        {
            if (current is null || !SameDrive(drive.Root, current.Root))
            {
                folders.AddRange(drive.Folders);
            }
        }

        return folders.OrderByDescending(f => f.Bytes).Take(limit).ToList();
    }

    private static bool SameDrive(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<DriveFolders>))]
internal sealed partial class FolderHistoryJsonContext : JsonSerializerContext;
