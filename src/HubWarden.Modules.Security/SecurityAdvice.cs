using HubWarden.Core.Health;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Security;

public enum SecurityGroup
{
    Startup,
    Protection,
    Exposure,
}

/// <summary>What one check is, why it matters and where to change it. Note is empty when there is nothing to add.</summary>
public sealed record SecurityAdvice(SecurityGroup Group, string What, string Why, string Note, WindowsScreen Screen, string ScreenName)
{
    /// <summary>True when the button opens HubWarden's Secure Boot guide instead of a Windows screen.</summary>
    public bool OpensGuide { get; init; }

    public static SecurityAdvice For(SecurityCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var todo = check.State is SecurityState.Off or SecurityState.Warning or SecurityState.Optional;
        return check.Id switch
        {
            SecurityRules.SecureBootId => SecureBoot(check),
            SecurityRules.TpmId => new(
                SecurityGroup.Startup,
                T("A hardware safe that keeps the encryption and sign-in keys."),
                T("Even if someone steals the drive, the keys stay in the PC."),
                todo ? T("It is turned on in the BIOS, under a name such as TPM, fTPM or PTT. The website of your PC or motherboard maker shows where.") : string.Empty,
                WindowsScreen.SecurityProcessor,
                T("Windows Security, Security processor")),
            SecurityRules.EncryptionId => Encryption(check),
            SecurityRules.AntivirusId => new(
                SecurityGroup.Protection,
                T("It watches files and programs in real time."),
                T("It is the first barrier against malware."),
                string.Empty,
                WindowsScreen.VirusProtection,
                T("Windows Security, Virus protection")),
            SecurityRules.FirewallId => new(
                SecurityGroup.Protection,
                T("It filters the connections that come into the PC."),
                T("It stops a device on the same network from reaching your programs."),
                string.Empty,
                WindowsScreen.Firewall,
                T("Windows Security, Firewall")),
            SecurityRules.UacId => new(
                SecurityGroup.Protection,
                T("Windows asks you before it gives administrator rights."),
                T("A program cannot change the system behind your back."),
                todo ? T("Move the slider up to the second notch from the top, then choose OK.") : string.Empty,
                WindowsScreen.UserAccountControl,
                T("Control Panel, User Account Control")),
            SecurityRules.MemoryIntegrityId => new(
                SecurityGroup.Protection,
                T("Windows isolates the most sensitive part of its memory."),
                T("A trapped driver can no longer take control of the system."),
                todo ? T("An old driver can prevent it: Windows then gives you its name, to find in the Drivers tab. Some games may lose a little speed.") : string.Empty,
                WindowsScreen.CoreIsolation,
                T("Windows Security, Core isolation")),
            SecurityRules.RansomwareId => Ransomware(check, todo),
            SecurityRules.UpdatesId => new(
                SecurityGroup.Exposure,
                T("Windows installs its security fixes by itself."),
                T("Most attacks use flaws that are already fixed."),
                string.Empty,
                WindowsScreen.WindowsUpdate,
                T("Settings, Windows Update")),
            SecurityRules.RemoteDesktopId => new(
                SecurityGroup.Exposure,
                T("It lets another device control this PC."),
                T("Open without a need, it is a door attackers look for."),
                todo ? T("If you use it, keep it, with a strong password, and never open it to the Internet on your router.") : string.Empty,
                WindowsScreen.RemoteDesktop,
                T("Settings, Remote Desktop")),
            SecurityRules.Smb1Id => new(
                SecurityGroup.Exposure,
                T("An old way to share files, given up by Microsoft."),
                T("The WannaCry malware spread through it in 2017."),
                todo ? T("Open More Windows features, then untick SMB 1.0/CIFS. An old network drive or printer may need it: check them afterwards.") : string.Empty,
                WindowsScreen.OptionalFeatures,
                T("Settings, Optional features")),
            _ => new(
                SecurityGroup.Exposure,
                T("A standard account cannot change Windows without a password."),
                T("A mistake or malware then does far less damage."),
                todo ? T("This is how almost every PC is set up, not a fault. First create a second account, as administrator, before you change yours.") : string.Empty,
                WindowsScreen.OtherUsers,
                T("Settings, Other users")),
        };
    }

    private static SecurityAdvice Encryption(SecurityCheck check)
    {
        var advice = new SecurityAdvice(
            SecurityGroup.Startup,
            T("The content of the drive cannot be read without this PC or its recovery key."),
            T("If the PC is stolen or lost, your files stay protected."),
            check.State switch
            {
                SecurityState.Good => T("Make sure you know where your recovery key is: without it, your files could be lost."),
                SecurityState.Unknown => string.Empty,
                _ => T("Useful on a laptop, less on a PC that never leaves home. Before you turn it on, save the recovery key somewhere else: without it, your files could be lost."),
            },
            WindowsScreen.DeviceEncryption,
            T("Settings, Device encryption. If this page does not show, your PC does not offer it."));
        return check.Hint switch
        {
            SecurityHint.BitLockerPanel => advice with { Screen = WindowsScreen.BitLocker, ScreenName = T("Control Panel, BitLocker") },
            SecurityHint.EncryptionNotOffered => advice with
            {
                Note = T("Windows Home only offers it with a TPM chip and Secure Boot turned on. Start with the point of this group that is not in place, if you want encryption."),
                Screen = WindowsScreen.None,
                ScreenName = string.Empty,
            },
            _ => advice,
        };
    }

    private static SecurityAdvice Ransomware(SecurityCheck check, bool todo)
    {
        var advice = new SecurityAdvice(
            SecurityGroup.Protection,
            T("Only allowed programs can change Documents, Pictures and Desktop."),
            T("Ransomware can no longer encrypt these folders."),
            todo ? T("Windows leaves it off because it sometimes blocks games or honest programs. A regular backup is still the best protection.") : string.Empty,
            WindowsScreen.RansomwareProtection,
            T("Windows Security, Ransomware protection"));

        // Windows closes its page when Defender is not the active antivirus.
        return check.Hint == SecurityHint.OtherAntivirus
            ? advice with
            {
                Note = T("This Windows protection only works with Microsoft Defender. Your antivirus may have its own: look for ransomware in its settings. A regular backup is still the best protection."),
                Screen = WindowsScreen.VirusProtection,
                ScreenName = T("Windows Security, Virus protection"),
            }
            : advice;
    }

    private static SecurityAdvice SecureBoot(SecurityCheck check)
    {
        var advice = new SecurityAdvice(
            SecurityGroup.Startup,
            T("At startup, the PC refuses any program that is not signed by a known publisher."),
            T("Without it, malware can load before Windows and stay hidden from the antivirus."),
            string.Empty,
            WindowsScreen.DeviceSecurity,
            T("Windows Security, Device security"));
        return check switch
        {
            { State: SecurityState.Good or SecurityState.Unknown } => advice,

            // On, but with the certificates that expired in 2026.
            { OldCertificates: true } => advice with
            {
                Note = T("The 2011 certificates expired in 2026. The PC still starts, but no longer gets new startup protections. Windows Update installs the new ones: install every update, then restart. Some PCs also need a BIOS update from their maker."),
                Screen = WindowsScreen.WindowsUpdate,
                ScreenName = T("Settings, Windows Update"),
            },
            _ => advice with
            {
                Note = T("It is turned on in the BIOS, not in Windows. Badly prepared, the PC may no longer start: the guide first checks that yours is ready."),
                Screen = WindowsScreen.None,
                ScreenName = T("Step by step guide"),
                OpensGuide = true,
            },
        };
    }
}
