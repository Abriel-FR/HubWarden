using System.Runtime.InteropServices;
using HubWarden.Core.Health;
using Microsoft.Win32;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Platform;

/// <summary>
/// Windows protections as Windows itself reports them: Security Center (wscapi.dll) for antivirus, firewall and
/// automatic updates, the registry for Secure Boot and UAC. No admin rights, nothing leaves the PC.
/// </summary>
internal static partial class SecurityStatus
{
    private const int Firewall = 0x1;
    private const int AutoUpdate = 0x2;
    private const int Antivirus = 0x4;

    private const int HealthGood = 0;
    private const int HealthNotMonitored = 1;
    private const int HealthPoor = 2;
    private const int HealthSnooze = 3;

    public static IReadOnlyList<SecurityCheck> Read() =>
    [
        FromProductList() ?? WithDefenderFallback(FromCenter("antivirus", T("Antivirus"), Antivirus, T("On"), T("Off or out of date"), T("Snoozed"))),
        FromCenter("firewall", T("Firewall"), Firewall, T("On"), T("Off"), T("Snoozed")),
        FromCenter("updates", T("Automatic updates"), AutoUpdate, T("On"), T("Turned off"), T("Paused")),
        SecureBoot(),
        Uac(),
    ];

    private static SecurityCheck FromCenter(string id, string name, int provider, string good, string poor, string snoozed)
    {
        try
        {
            if (WscGetSecurityProviderHealth(provider, out var health) != 0)
            {
                return new SecurityCheck(id, name, SecurityState.Unknown, T("Not reported by Windows"));
            }

            return health switch
            {
                HealthGood => new SecurityCheck(id, name, SecurityState.Good, good),
                HealthPoor => new SecurityCheck(id, name, SecurityState.Off, poor),
                HealthSnooze => new SecurityCheck(id, name, SecurityState.Warning, snoozed),
                HealthNotMonitored => new SecurityCheck(id, name, SecurityState.Unknown, T("Not monitored")),
                _ => new SecurityCheck(id, name, SecurityState.Unknown, T("Not reported by Windows")),
            };
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return new SecurityCheck(id, name, SecurityState.Unknown, T("Not reported by Windows"));
        }
    }

    // Security Center's own product list (what the Windows Security app shows): one entry per antivirus with
    // its real-time state, readable without admin rights. Null when Windows does not answer.
    private static SecurityCheck? FromProductList()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            var products = new List<(string Name, int State)>();
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    if (item["displayName"] is string name && item["productState"] is uint state)
                    {
                        products.Add((name, (int)state));
                    }
                }
            }

            return AntivirusProducts.Read(products);
        }
        catch (Exception e) when (e is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    // Some PCs answer "not monitored" for the antivirus although Microsoft Defender runs. Defender's own
    // settings (readable without admin rights) then tell whether real-time protection is on.
    private static SecurityCheck WithDefenderFallback(SecurityCheck check)
    {
        if (check.State != SecurityState.Unknown)
        {
            return check;
        }

        const string defender = @"SOFTWARE\Microsoft\Windows Defender";
        const string policy = @"SOFTWARE\Policies\Microsoft\Windows Defender";
        if (ReadDword(policy, "DisableAntiSpyware") == 1 || ReadDword(defender, "DisableAntiSpyware") == 1)
        {
            return check;
        }

        var realTimeOff = ReadDword($@"{policy}\Real-Time Protection", "DisableRealtimeMonitoring") == 1
            || ReadDword($@"{defender}\Real-Time Protection", "DisableRealtimeMonitoring") == 1;
        if (!KeyExists($@"{defender}\Real-Time Protection"))
        {
            return check;
        }

        return realTimeOff
            ? new SecurityCheck(check.Id, check.Name, SecurityState.Off, T("Microsoft Defender real-time protection is off"))
            : new SecurityCheck(check.Id, check.Name, SecurityState.Good, "Microsoft Defender");
    }

    private static bool KeyExists(string path)
    {
        try
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hive.OpenSubKey(path);
            return key is not null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static SecurityCheck SecureBoot() =>
        ReadDword(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") switch
        {
            1 => new SecurityCheck("secureboot", T("Secure Boot"), SecurityState.Good, T("On")),
            0 => new SecurityCheck("secureboot", T("Secure Boot"), SecurityState.Warning, T("Off: can be turned on in the PC's UEFI settings")),
            _ => new SecurityCheck("secureboot", T("Secure Boot"), SecurityState.Unknown, T("Not supported or not reported")),
        };

    private static SecurityCheck Uac()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        return (ReadDword(key, "EnableLUA"), ReadDword(key, "ConsentPromptBehaviorAdmin")) switch
        {
            (0, _) => new SecurityCheck("uac", T("User Account Control"), SecurityState.Off, T("Off: every program runs with full rights")),
            (_, 0) => new SecurityCheck("uac", T("User Account Control"), SecurityState.Warning, T("Never asks: admin rights are given silently")),
            (1, _) => new SecurityCheck("uac", T("User Account Control"), SecurityState.Good, T("On")),
            _ => new SecurityCheck("uac", T("User Account Control"), SecurityState.Unknown, T("Not reported")),
        };
    }

    private static int? ReadDword(string path, string name)
    {
        try
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hive.OpenSubKey(path);
            return key?.GetValue(name) as int?;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    [LibraryImport("wscapi.dll")]
    private static partial int WscGetSecurityProviderHealth(int providers, out int health);
}
