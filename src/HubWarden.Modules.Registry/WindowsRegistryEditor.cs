using System.Runtime.Versioning;
using HubWarden.Core.Elevation;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Registry;

/// <summary>Registry writes, used only by the elevated helper after a backup.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryEditor : IRegistryEditor
{
    public void DeleteKeyTree(RegistryRoot root, string path)
    {
        var slash = path.LastIndexOf('\\');
        if (slash <= 0)
        {
            throw new ArgumentException("A hive's top-level key is never deleted.", nameof(path));
        }

        using var hive = WindowsRegistryView.OpenHive(root);
        using var parent = hive.OpenSubKey(path[..slash], writable: true);
        parent?.DeleteSubKeyTree(path[(slash + 1)..], throwOnMissingSubKey: false);
    }

    public void DeleteValue(RegistryRoot root, string path, string name)
    {
        using var hive = WindowsRegistryView.OpenHive(root);
        using var key = hive.OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public void SetString(RegistryRoot root, string path, string name, string value)
    {
        using var hive = WindowsRegistryView.OpenHive(root);
        using var key = hive.OpenSubKey(path, writable: true) ?? throw new IOException("Key not found.");
        var kind = key.GetValueKind(name) == RegistryValueKind.ExpandString ? RegistryValueKind.ExpandString : RegistryValueKind.String;
        key.SetValue(name, value, kind);
    }
}

/// <summary>One registry backup (a .reg file written before a clean-up).</summary>
public sealed record RegistryBackup(string Id, DateTimeOffset CreatedAt, string Title, string Path);

/// <summary>
/// Backups live in %ProgramData%\HubWarden\RegistryBackups, writable by administrators only.
/// A user-writable folder would let malware plant a .reg file that the elevated "restore" would import.
/// </summary>
public static partial class RegistryBackups
{
    public static string Folder => System.IO.Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HubWarden", "RegistryBackups");

    /// <summary>Backup ids are timestamps (yyyyMMdd-HHmmss): the only thing the app may send to the helper.</summary>
    public static bool IsValidId(string id) => IdPattern().IsMatch(id);

    /// <summary>Lists backups, newest first. Read-only, works without admin rights.</summary>
    public static IReadOnlyList<RegistryBackup> List()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }

        var result = new List<RegistryBackup>();
        foreach (var file in Directory.EnumerateFiles(Folder, "*.reg"))
        {
            // Only files written by the elevated helper count: anything else could have been planted.
            if (OperatingSystem.IsWindows() && !IsTrusted(file))
            {
                continue;
            }

            var id = System.IO.Path.GetFileNameWithoutExtension(file);
            if (!IsValidId(id) || !DateTime.TryParseExact(id, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.AssumeUniversal, out var created))
            {
                continue;
            }

            string title;
            try
            {
                title = RegFile.ReadTitle(File.ReadAllText(file, Encoding.Unicode)) ?? T("Registry backup");
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            result.Add(new RegistryBackup(id, new DateTimeOffset(created.ToUniversalTime(), TimeSpan.Zero), title, file));
        }

        return result.OrderByDescending(b => b.CreatedAt).ToList();
    }

    private const string UnremovableFile = "unremovable.txt";
    private const int MaxUnremovable = 2000;

    /// <summary>
    /// Fingerprints of entries the helper could not remove. Read without admin rights; only a file written by
    /// the helper (owned by Administrators) counts, and only well-formed fingerprints are kept.
    /// </summary>
    public static IReadOnlySet<string> ReadUnremovable()
    {
        var path = System.IO.Path.Join(Folder, UnremovableFile);
        try
        {
            if (!File.Exists(path) || (OperatingSystem.IsWindows() && !IsTrusted(path)))
            {
                return new HashSet<string>();
            }

            return File.ReadLines(path).Take(MaxUnremovable).Where(RegistryFixArguments.IsFixId).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>();
        }
    }

    /// <summary>Adds fingerprints to the unremovable list (elevated helper only).</summary>
    [SupportedOSPlatform("windows")]
    public static void SaveUnremovable(IEnumerable<string> fixIds)
    {
        EnsureSecureFolder();
        var all = ReadUnremovable().Concat(fixIds.Where(RegistryFixArguments.IsFixId)).Distinct(StringComparer.Ordinal).TakeLast(MaxUnremovable).ToList();
        var path = System.IO.Path.Join(Folder, UnremovableFile);
        var temp = System.IO.Path.Join(Folder, $"{Guid.NewGuid():N}.tmp");
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            foreach (var id in all)
            {
                writer.WriteLine(id);
            }
        }

        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Writes a new backup (elevated helper only). Throws if the folder cannot be secured.</summary>
    [SupportedOSPlatform("windows")]
    public static string Save(string content, DateTimeOffset now)
    {
        EnsureSecureFolder();
        var id = now.UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var path = System.IO.Path.Join(Folder, id + ".reg");

        // CreateNew: never overwrite or follow something that is already there.
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, Encoding.Unicode);
        writer.Write(content);
        return id;
    }

    /// <summary>
    /// Creates (or re-locks) HubWarden's ProgramData folders: owner Administrators, no inherited rights,
    /// full control for SYSTEM and Administrators, read-only for Users.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static void EnsureSecureFolder()
    {
        var parent = System.IO.Path.GetDirectoryName(Folder)!;
        foreach (var info in new[] { parent, Folder }.Select(Directory.CreateDirectory))
        {
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException("Refusing a linked folder for backups.");
            }

            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var security = new DirectorySecurity();
            security.SetOwner(admins);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);
        }

        // The folder may have been created by a standard user before (ProgramData lets users do that), with files
        // that keep their own owner and rights. Remove everything not owned by Administrators or SYSTEM.
        foreach (var entry in new DirectoryInfo(Folder).EnumerateFileSystemInfos())
        {
            if (entry is FileInfo file && IsTrusted(file.FullName))
            {
                continue;
            }

            if (entry is DirectoryInfo directory)
            {
                directory.Delete(recursive: true);
            }
            else
            {
                entry.Attributes = FileAttributes.Normal;
                entry.Delete();
            }
        }
    }

    /// <summary>True when the file is owned by Administrators or SYSTEM and is not a link.</summary>
    [SupportedOSPlatform("windows")]
    public static bool IsTrusted(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return false;
            }

            var owner = info.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner is not null
                && (owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || owner.IsWellKnown(WellKnownSidType.LocalSystemSid));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^\d{8}-\d{6}$")]
    private static partial Regex IdPattern();
}
