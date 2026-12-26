using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Registry;

/// <summary>
/// Read-only security hygiene of the registry: entries that start a file that no longer exists (orphans),
/// and three rare persistence places malware likes (IFEO debugger, AppInit_DLLs, Winlogon).
/// Anything that cannot be resolved with certainty is skipped: precision over exhaustiveness.
/// </summary>
public sealed class RegistryScanner(IRegistryView registry, IFileProbe files, PathResolver paths)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string RunWow = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnceWow = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string Services = @"SYSTEM\CurrentControlSet\Services";
    private const string Clsid = @"Software\Classes\CLSID";
    private const string ClsidWow = @"Software\WOW6432Node\Classes\CLSID";
    private const string Overlays = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers";
    private const string Ifeo = @"Software\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string IfeoWow = @"Software\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string Windows = @"Software\Microsoft\Windows NT\CurrentVersion\Windows";
    private const string WindowsWow = @"Software\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows";
    private const string Winlogon = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";

    private static string WritableNote => " " + T("The missing file was in a folder that programs can write to without admin rights: malware could put a file with this exact name there and Windows would run it. Removing the entry closes that door.");

    private static readonly string[] ShellObjects =
        ["*", "AllFilesystemObjects", "Directory", @"Directory\Background", "Drive", "Folder", "DesktopBackground"];

    /// <summary>Every location this scanner reads. The elevated helper only accepts fixes under these.</summary>
    public static IReadOnlyList<(RegistryRoot Root, string Path)> Locations { get; } =
    [
        (RegistryRoot.CurrentUser, Run), (RegistryRoot.CurrentUser, RunOnce),
        (RegistryRoot.LocalMachine, Run), (RegistryRoot.LocalMachine, RunOnce),
        (RegistryRoot.LocalMachine, RunWow), (RegistryRoot.LocalMachine, RunOnceWow),
        (RegistryRoot.LocalMachine, Services),
        (RegistryRoot.CurrentUser, Clsid), (RegistryRoot.LocalMachine, Clsid), (RegistryRoot.LocalMachine, ClsidWow),
        .. ShellObjects.Select(o => (RegistryRoot.CurrentUser, $@"Software\Classes\{o}\shellex\ContextMenuHandlers")),
        .. ShellObjects.Select(o => (RegistryRoot.LocalMachine, $@"Software\Classes\{o}\shellex\ContextMenuHandlers")),
        (RegistryRoot.LocalMachine, Overlays),
        (RegistryRoot.LocalMachine, Ifeo), (RegistryRoot.LocalMachine, IfeoWow),
        (RegistryRoot.LocalMachine, Windows), (RegistryRoot.LocalMachine, WindowsWow),
        (RegistryRoot.LocalMachine, Winlogon), (RegistryRoot.CurrentUser, Winlogon),
    ];

    public IReadOnlyList<RegistryIssue> Scan(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var issues = new List<RegistryIssue>();
        progress?.Report(new ScanProgress(0, T("Checking startup entries...")));
        ScanStartup(issues);
        cancellationToken.ThrowIfCancellationRequested();

        progress?.Report(new ScanProgress(10, T("Checking services and drivers...")));
        ScanServices(issues, cancellationToken);

        progress?.Report(new ScanProgress(30, T("Checking File Explorer add-ons...")));
        var shellClsids = ScanShellExtensions(issues);
        cancellationToken.ThrowIfCancellationRequested();

        progress?.Report(new ScanProgress(40, T("Checking software components (COM)...")));
        ScanCom(issues, shellClsids, cancellationToken);

        progress?.Report(new ScanProgress(95, T("Checking unusual startup hooks...")));
        ScanPersistence(issues);

        // Client rule: never list an entry HubWarden cannot remove. Unusual startup hooks stay visible
        // whatever their permissions: they are a security warning, not clean-up.
        issues.RemoveAll(i => i.Category != RegistryCategory.Persistence && !i.Targets.All(registry.CanAdminChange));

        progress?.Report(new ScanProgress(100, issues.Count == 0 ? T("Nothing to clean.") : T("{0} entries found.", issues.Count)));
        return issues;
    }

    private void ScanStartup(List<RegistryIssue> issues)
    {
        foreach (var (root, path, wow) in new[]
        {
            (RegistryRoot.CurrentUser, Run, false), (RegistryRoot.CurrentUser, RunOnce, false),
            (RegistryRoot.LocalMachine, Run, false), (RegistryRoot.LocalMachine, RunOnce, false),
            (RegistryRoot.LocalMachine, RunWow, true), (RegistryRoot.LocalMachine, RunOnceWow, true),
        })
        {
            foreach (var name in registry.ValueNames(root, path))
            {
                var command = registry.Value(root, path, name) as string;
                if (FindMissing(command, wow) is not { } missing)
                {
                    continue;
                }

                var writable = paths.IsUserWritable(missing);
                issues.Add(new RegistryIssue(
                    RegistryCategory.Startup,
                    RegistryRisk.SafeToRemove,
                    name.Length == 0 ? T("(unnamed entry)") : name,
                    T("This entry asks Windows to start {0} when you sign in, but the file no longer exists (the program was probably uninstalled). The entry does nothing useful.", missing) + (writable ? WritableNote : string.Empty),
                    command!,
                    missing,
                    writable,
                    [new RegistryTarget(root, path, name, RegistryAction.DeleteValue)]));
            }
        }
    }

    private void ScanServices(List<RegistryIssue> issues, CancellationToken cancellationToken)
    {
        foreach (var name in registry.SubKeyNames(RegistryRoot.LocalMachine, Services))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = $@"{Services}\{name}";
            if (registry.Value(RegistryRoot.LocalMachine, key, "ImagePath") is not string imagePath)
            {
                continue;
            }

            var command = imagePath;
            var file = paths.Resolve(imagePath);
            if (file is not null && PathResolver.FileName(file).Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Shared services: the real code is the ServiceDll.
                command = registry.Value(RegistryRoot.LocalMachine, $@"{key}\Parameters", "ServiceDll") as string
                    ?? registry.Value(RegistryRoot.LocalMachine, key, "ServiceDll") as string;
                file = command is null ? null : paths.Resolve(command);
            }

            if (file is null || IsWindowsFile(file) || files.Probe(file) != FileState.Missing)
            {
                continue;
            }

            var isDriver = registry.Value(RegistryRoot.LocalMachine, key, "Type") is int type && (type & 0xF) != 0;
            var writable = paths.IsUserWritable(file);
            issues.Add(new RegistryIssue(
                isDriver ? RegistryCategory.Drivers : RegistryCategory.Services,
                RegistryRisk.ToCheck,
                DisplayName(key, name),
                (isDriver
                    ? T("Windows still lists the driver \"{0}\", but its file {1} no longer exists, so it cannot start. It usually comes from uninstalled software. Remove it only if you no longer use that software.", name, file)
                    : T("Windows still lists the service \"{0}\", but its file {1} no longer exists, so it cannot start. It usually comes from uninstalled software. Remove it only if you no longer use that software.", name, file))
                + (writable ? WritableNote : string.Empty),
                command!,
                file,
                writable,
                [new RegistryTarget(RegistryRoot.LocalMachine, key, null, RegistryAction.DeleteKey)]));
        }
    }

    private HashSet<string> ScanShellExtensions(List<RegistryIssue> issues)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var handlers = new List<(RegistryRoot Root, string Path)>();
        foreach (var root in new[] { RegistryRoot.CurrentUser, RegistryRoot.LocalMachine })
        {
            handlers.AddRange(ShellObjects.Select(o => (root, $@"Software\Classes\{o}\shellex\ContextMenuHandlers")));
        }

        handlers.Add((RegistryRoot.LocalMachine, Overlays));
        foreach (var (root, path) in handlers)
        {
            foreach (var handler in registry.SubKeyNames(root, path))
            {
                var key = $@"{path}\{handler}";
                var clsid = registry.Value(root, key, string.Empty) as string;
                if (string.IsNullOrWhiteSpace(clsid) || !clsid.TrimStart().StartsWith('{'))
                {
                    clsid = handler;
                }

                clsid = clsid.Trim();
                if (!clsid.StartsWith('{') || FindServer(clsid) is not { } server)
                {
                    continue;
                }

                if (FindMissing(server.Command, server.Wow) is not { } missing || IsWindowsFile(missing))
                {
                    continue;
                }

                var writable = paths.IsUserWritable(missing);
                found.Add($"{server.Root}:{server.Key}");
                issues.Add(new RegistryIssue(
                    RegistryCategory.ShellExtensions,
                    RegistryRisk.SafeToRemove,
                    handler.StartsWith('{') ? clsid : handler,
                    path == Overlays
                        ? T("A File Explorer icon overlay points to {0}, which no longer exists. Removing it also frees one of the few overlay slots Windows allows.", missing)
                        : T("A right-click menu add-on of File Explorer points to {0}, which no longer exists.", missing)
                          + (writable ? WritableNote : string.Empty),
                    server.Command,
                    missing,
                    writable,
                    [
                        new RegistryTarget(root, key, null, RegistryAction.DeleteKey),
                        new RegistryTarget(server.Root, server.Key, null, RegistryAction.DeleteKey),
                    ]));
            }
        }

        return found;
    }

    private void ScanCom(List<RegistryIssue> issues, HashSet<string> alreadyReported, CancellationToken cancellationToken)
    {
        foreach (var (root, path, wow) in new[]
        {
            (RegistryRoot.CurrentUser, Clsid, false),
            (RegistryRoot.LocalMachine, Clsid, false),
            (RegistryRoot.LocalMachine, ClsidWow, true),
        })
        {
            foreach (var clsid in registry.SubKeyNames(root, path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = $@"{path}\{clsid}";
                if (alreadyReported.Contains($"{root}:{key}"))
                {
                    continue;
                }

                foreach (var server in new[] { "InprocServer32", "LocalServer32" })
                {
                    var command = registry.Value(root, $@"{key}\{server}", string.Empty) as string;
                    if (FindMissing(command, wow) is not { } missing || IsWindowsFile(missing))
                    {
                        continue;
                    }

                    var writable = paths.IsUserWritable(missing);
                    var name = registry.Value(root, key, string.Empty) as string;
                    issues.Add(new RegistryIssue(
                        RegistryCategory.Com,
                        RegistryRisk.SafeToRemove,
                        string.IsNullOrWhiteSpace(name) ? clsid : name.Trim(),
                        T("A software component (COM) registered by a program points to {0}, which no longer exists. Nothing can use it any more.", missing) + (writable ? WritableNote : string.Empty),
                        command!,
                        missing,
                        writable,
                        [new RegistryTarget(root, key, null, RegistryAction.DeleteKey)]));
                    break;
                }
            }
        }
    }

    private void ScanPersistence(List<RegistryIssue> issues)
    {
        foreach (var path in new[] { Ifeo, IfeoWow })
        {
            foreach (var program in registry.SubKeyNames(RegistryRoot.LocalMachine, path))
            {
                var key = $@"{path}\{program}";
                if (registry.Value(RegistryRoot.LocalMachine, key, "Debugger") is not string debugger || string.IsNullOrWhiteSpace(debugger))
                {
                    continue;
                }

                issues.Add(new RegistryIssue(
                    RegistryCategory.Persistence,
                    RegistryRisk.ToCheck,
                    T("{0} is redirected", program),
                    T("When {0} starts, Windows runs \"{1}\" instead. Tools such as Process Explorer or debuggers do this on purpose; malware does it to hijack or block a program. If you did not set this up, remove it.", program, debugger.Trim()),
                    debugger,
                    null,
                    false,
                    [new RegistryTarget(RegistryRoot.LocalMachine, key, "Debugger", RegistryAction.DeleteValue)]));
            }
        }

        foreach (var path in new[] { Windows, WindowsWow })
        {
            var dlls = registry.Value(RegistryRoot.LocalMachine, path, "AppInit_DLLs") as string;
            if (string.IsNullOrWhiteSpace(dlls) || registry.Value(RegistryRoot.LocalMachine, path, "LoadAppInit_DLLs") is not 1)
            {
                continue;
            }

            issues.Add(new RegistryIssue(
                RegistryCategory.Persistence,
                RegistryRisk.ToCheck,
                path == Windows ? "AppInit_DLLs" : T("AppInit_DLLs (32-bit)"),
                T("Windows loads {0} into almost every program that starts. Some old software did this; on Windows 11 it is rare and often a sign of adware or malware.", dlls.Trim()),
                dlls,
                null,
                false,
                [new RegistryTarget(RegistryRoot.LocalMachine, path, "AppInit_DLLs", RegistryAction.ResetValue, string.Empty)]));
        }

        var windows = paths.WindowsFolder;
        if (registry.Value(RegistryRoot.LocalMachine, Winlogon, "Shell") is string shell && !IsDefaultShell(shell))
        {
            issues.Add(WinlogonShell(RegistryRoot.LocalMachine, shell, RegistryAction.ResetValue, "explorer.exe"));
        }

        if (registry.Value(RegistryRoot.CurrentUser, Winlogon, "Shell") is string userShell && !string.IsNullOrWhiteSpace(userShell)
            && !IsDefaultShell(userShell))
        {
            issues.Add(WinlogonShell(RegistryRoot.CurrentUser, userShell, RegistryAction.DeleteValue, null));
        }

        if (registry.Value(RegistryRoot.LocalMachine, Winlogon, "Userinit") is string userinit)
        {
            var extra = userinit.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(e => !IsWindowsProgram(e, "system32\\userinit.exe") && !e.Equals("userinit.exe", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (extra.Count > 0)
            {
                issues.Add(new RegistryIssue(
                    RegistryCategory.Persistence,
                    RegistryRisk.ToCheck,
                    T("Sign-in program (Userinit)"),
                    T("When you sign in, Windows also runs {0}. Normally only userinit.exe runs there; malware adds itself to this list.", string.Join(", ", extra)),
                    userinit,
                    null,
                    false,
                    [new RegistryTarget(RegistryRoot.LocalMachine, Winlogon, "Userinit", RegistryAction.ResetValue, $@"{windows}\system32\userinit.exe,")]));
            }
        }
    }

    private static RegistryIssue WinlogonShell(RegistryRoot root, string shell, RegistryAction action, string? resetTo) => new(
        RegistryCategory.Persistence,
        RegistryRisk.ToCheck,
        root == RegistryRoot.CurrentUser ? T("Desktop program (your account)") : T("Desktop program (Shell)"),
        T("When you sign in, Windows starts \"{0}\" as the desktop instead of the usual explorer.exe. Kiosk setups do this on purpose; malware does it to start first.", shell.Trim()),
        shell,
        null,
        false,
        [new RegistryTarget(root, Winlogon, "Shell", action, resetTo)]);

    private bool IsDefaultShell(string shell)
    {
        var value = shell.Trim().TrimEnd(',').Trim();
        return value.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || IsWindowsProgram(value, "explorer.exe");
    }

    private bool IsWindowsProgram(string value, string relative) =>
        string.Equals(paths.Expand(value), $@"{paths.WindowsFolder}\{relative}", StringComparison.OrdinalIgnoreCase);

    private bool IsWindowsFile(string path) =>
        path.StartsWith(paths.WindowsFolder + "\\", StringComparison.OrdinalIgnoreCase);

    private string? FindMissing(string? command, bool wow)
    {
        var file = paths.Resolve(command, wow);
        return file is not null && files.Probe(file) == FileState.Missing ? file : null;
    }

    private (RegistryRoot Root, string Key, string Command, bool Wow)? FindServer(string clsid)
    {
        foreach (var (root, path) in new[] { (RegistryRoot.CurrentUser, Clsid), (RegistryRoot.LocalMachine, Clsid) })
        {
            var key = $@"{path}\{clsid}";
            if (registry.Value(root, $@"{key}\InprocServer32", string.Empty) is string command && command.Trim().Length > 0)
            {
                return (root, key, command, false);
            }
        }

        return null;
    }

    private string DisplayName(string key, string name) =>
        registry.Value(RegistryRoot.LocalMachine, key, "DisplayName") is string display && display.Length > 0 && !display.StartsWith('@')
            ? display
            : name;
}
