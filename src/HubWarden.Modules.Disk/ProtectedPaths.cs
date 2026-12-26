using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

/// <summary>
/// Items HubWarden never sends to the Recycle Bin: drive roots, Windows and program folders,
/// system files at the root of a drive, the user profile folder and its parents, AppData.
/// Pure string logic on Windows paths (testable on any OS).
/// </summary>
public sealed class ProtectedPaths
{
    private static readonly HashSet<string> RootFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information",
        "Recovery", "Boot", "EFI", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "PerfLogs", "OneDriveTemp",
    };

    private static readonly HashSet<string> RootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "DumpStack.log", "DumpStack.log.tmp",
    };

    private readonly string[] _protectedTrees;
    private readonly string[] _protectedExact;

    /// <summary>Creates rules from explicit folder lists.</summary>
    /// <param name="protectedTrees">Folders protected with everything inside (e.g. the Windows folder).</param>
    /// <param name="protectedExact">Folders protected themselves but not their content (e.g. the user profile).</param>
    public ProtectedPaths(IEnumerable<string> protectedTrees, IEnumerable<string> protectedExact)
    {
        _protectedTrees = protectedTrees.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Normalize).ToArray();
        _protectedExact = protectedExact.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Normalize).ToArray();
    }

    /// <summary>Rules for the current Windows installation.</summary>
    /// <param name="protectAppData">Also protect everything in AppData: no place to file documents.</param>
    public static ProtectedPaths ForCurrentUser(bool protectAppData = false)
    {
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = F(Environment.SpecialFolder.UserProfile);
        var exact = new List<string> { profile, Path.Join(profile, "AppData"), F(Environment.SpecialFolder.ApplicationData), F(Environment.SpecialFolder.LocalApplicationData) };
        for (var p = Path.GetDirectoryName(profile); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
        {
            exact.Add(p); // C:\Users
        }

        var trees = new[]
        {
            F(Environment.SpecialFolder.Windows), F(Environment.SpecialFolder.ProgramFiles), F(Environment.SpecialFolder.ProgramFilesX86),
            F(Environment.SpecialFolder.CommonApplicationData), protectAppData ? Path.Join(profile, "AppData") : Path.Join(profile, "AppData", "LocalLow"),
        };
        return new ProtectedPaths(trees, exact);
    }

    /// <summary>Why <paramref name="path"/> is protected, or null if it may be sent to the Recycle Bin.</summary>
    public string? Reason(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return T("Unknown item.");
        }

        var p = Normalize(path);
        var segments = p.Split('\\');
        if (segments.Length <= 1)
        {
            return T("A whole drive cannot be deleted.");
        }

        if (segments.Length == 2 && RootFiles.Contains(segments[1]))
        {
            return T("Windows system file.");
        }

        if (RootFolders.Contains(segments[1]))
        {
            return T("Windows or program folder: protected.");
        }

        foreach (var tree in _protectedTrees)
        {
            if (p.Equals(tree, StringComparison.OrdinalIgnoreCase) || p.StartsWith(tree + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return T("Windows or program folder: protected.");
            }
        }

        foreach (var exact in _protectedExact)
        {
            if (p.Equals(exact, StringComparison.OrdinalIgnoreCase))
            {
                return T("Your user folder or a parent of it: protected.");
            }
        }

        return null;
    }

    private static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
