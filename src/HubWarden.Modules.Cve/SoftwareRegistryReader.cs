using System.Runtime.Versioning;
using Microsoft.Win32;

namespace HubWarden.Modules.Cve;

/// <summary>Reads the "Uninstall" keys that Settings > Apps uses. Read-only, no admin rights needed.</summary>
[SupportedOSPlatform("windows")]
internal static class SoftwareRegistryReader
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<UninstallEntry> ReadAll(CancellationToken cancellationToken)
    {
        var entries = new List<UninstallEntry>();
        Read(RegistryHive.LocalMachine, RegistryView.Registry64, InstallScope.Machine, entries, cancellationToken);
        Read(RegistryHive.LocalMachine, RegistryView.Registry32, InstallScope.Machine, entries, cancellationToken);
        Read(RegistryHive.CurrentUser, RegistryView.Registry64, InstallScope.User, entries, cancellationToken);
        Read(RegistryHive.CurrentUser, RegistryView.Registry32, InstallScope.User, entries, cancellationToken);
        return entries;
    }

    private static void Read(RegistryHive hive, RegistryView view, InstallScope scope, List<UninstallEntry> entries, CancellationToken cancellationToken)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var uninstall = root.OpenSubKey(UninstallPath);
        if (uninstall is null)
        {
            return;
        }

        foreach (var name in uninstall.GetSubKeyNames())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var key = uninstall.OpenSubKey(name);
                if (key is null)
                {
                    continue;
                }

                entries.Add(new UninstallEntry(
                    key.GetValue("DisplayName") as string,
                    key.GetValue("Publisher") as string,
                    key.GetValue("DisplayVersion") as string,
                    key.GetValue("InstallDate") as string,
                    key.GetValue("SystemComponent") is int system && system == 1,
                    key.GetValue("ParentKeyName") as string,
                    key.GetValue("ReleaseType") as string,
                    scope,
                    key.GetValue("URLUpdateInfo") as string,
                    key.GetValue("URLInfoAbout") as string,
                    key.GetValue("HelpLink") as string));
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // A key we may not read is skipped; the rest of the list stays usable.
            }
        }
    }
}
