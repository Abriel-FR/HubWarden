using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Core.Health;

/// <summary>How the PC starts: Secure Boot only exists in UEFI mode.</summary>
public enum FirmwareMode
{
    Unknown,
    Bios,
    Uefi,
}

/// <summary>State of the system drive's encryption, from the "BitLocker" column of File Explorer.</summary>
public enum DriveEncryption
{
    Unknown,
    On,
    Off,
    Suspended,
}

/// <summary>Why the advice for a check differs from the usual one on this PC.</summary>
public enum SecurityHint
{
    None,

    /// <summary>Encryption is set in the BitLocker panel: every edition but Home.</summary>
    BitLockerPanel,

    /// <summary>Windows Home without Secure Boot or TPM: Settings has no encryption page.</summary>
    EncryptionNotOffered,

    /// <summary>Another antivirus replaces Microsoft Defender, and Windows hides the pages that need Defender.</summary>
    OtherAntivirus,
}

/// <summary>Raw values read from Windows. Null or Unknown = Windows did not say, which is never shown as a problem.</summary>
public sealed record SecurityFacts
{
    public bool? SecureBoot { get; init; }

    /// <summary>"NotStarted", "InProgress" or "Updated" (UEFICA2023Status): the 2011 certificates expired in 2026.</summary>
    public string? CertificateStatus { get; init; }

    public FirmwareMode Firmware { get; init; }

    /// <summary>Main version of the TPM; 0 = no TPM answers.</summary>
    public int? TpmVersion { get; init; }

    public DriveEncryption Encryption { get; init; }

    /// <summary>A PC with a battery is easier to lose or steal.</summary>
    public bool HasBattery { get; init; }

    public bool? MemoryIntegrity { get; init; }

    public bool? ControlledFolders { get; init; }

    public bool? RemoteDesktop { get; init; }

    public bool? Smb1 { get; init; }

    public bool? AdminAccount { get; init; }

    /// <summary>Windows Home only has "Device encryption"; the other editions have BitLocker.</summary>
    public bool? HomeEdition { get; init; }

    /// <summary>The active antivirus is not Microsoft Defender.</summary>
    public bool OtherAntivirus { get; init; }
}

/// <summary>Facts shown before the Secure Boot guide. Board is the maker and model of the motherboard, or empty.</summary>
public sealed record SecureBootSetup(FirmwareMode Firmware, int? TpmVersion, DriveEncryption Encryption, bool? SecureBoot, string Board)
{
    public static readonly SecureBootSetup Unknown = new(FirmwareMode.Unknown, null, DriveEncryption.Unknown, null, string.Empty);
}

/// <summary>Turns raw values into checks. A value Windows did not give stays Unknown: no false alarm.</summary>
public static class SecurityRules
{
    public const string SecureBootId = "secureboot";
    public const string TpmId = "tpm";
    public const string EncryptionId = "encryption";
    public const string AntivirusId = "antivirus";
    public const string FirewallId = "firewall";
    public const string UacId = "uac";
    public const string MemoryIntegrityId = "memoryintegrity";
    public const string RansomwareId = "ransomware";
    public const string UpdatesId = "updates";
    public const string RemoteDesktopId = "remotedesktop";
    public const string Smb1Id = "smb1";
    public const string AccountId = "account";

    /// <summary>Order of the Security tab: startup, protection, exposure.</summary>
    public static IReadOnlyList<string> Order { get; } =
    [
        SecureBootId, TpmId, EncryptionId,
        AntivirusId, FirewallId, UacId, MemoryIntegrityId, RansomwareId,
        UpdatesId, RemoteDesktopId, Smb1Id, AccountId,
    ];

    /// <summary>Checks made from <paramref name="facts"/>, joined with those Windows already sums up itself, in tab order.</summary>
    public static IReadOnlyList<SecurityCheck> Evaluate(SecurityFacts facts, IEnumerable<SecurityCheck> fromWindows)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(fromWindows);
        return new[]
        {
            SecureBoot(facts),
            Tpm(facts.TpmVersion),
            Encryption(facts),
            MemoryIntegrity(facts.MemoryIntegrity),
            Ransomware(facts),
            RemoteDesktop(facts.RemoteDesktop),
            Smb1(facts.Smb1),
            Account(facts.AdminAccount),
        }.Concat(fromWindows).OrderBy(c => Order.IndexOf(c.Id)).ToList();
    }

    private static int IndexOf(this IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return i;
            }
        }

        return ids.Count;
    }

    private static SecurityCheck SecureBoot(SecurityFacts facts)
    {
        var (state, detail) = facts switch
        {
            // Windows installed in the old mode would no longer start: never advise it here.
            { SecureBoot: not true, Firmware: FirmwareMode.Bios } => (SecurityState.Optional, T("Not available: this PC starts in the old BIOS mode")),
            { SecureBoot: true, CertificateStatus: "NotStarted" or "InProgress" } => (SecurityState.Warning, T("On, but its 2023 certificates are not installed yet")),
            { SecureBoot: true } => (SecurityState.Good, T("On")),
            { SecureBoot: false } => (SecurityState.Warning, T("Off")),
            _ => (SecurityState.Unknown, T("Not reported by Windows")),
        };
        return new SecurityCheck(SecureBootId, T("Secure Boot"), state, detail) { OldCertificates = facts.SecureBoot == true && state == SecurityState.Warning };
    }

    private static SecurityCheck Tpm(int? version)
    {
        var (state, detail) = version switch
        {
            null => (SecurityState.Unknown, T("Not reported by Windows")),
            0 => (SecurityState.Warning, T("Not found: it may be turned off in the BIOS")),
            1 => (SecurityState.Optional, T("Version 1.2, an older one")),
            _ => (SecurityState.Good, T("Version {0}.0", version)),
        };
        return new SecurityCheck(TpmId, T("TPM security chip"), state, detail);
    }

    private static SecurityCheck Encryption(SecurityFacts facts)
    {
        var (state, detail) = facts.Encryption switch
        {
            DriveEncryption.On => (SecurityState.Good, T("On")),
            DriveEncryption.Suspended => (SecurityState.Warning, T("Paused")),
            DriveEncryption.Off => (facts.HasBattery ? SecurityState.Warning : SecurityState.Optional, T("Off")),
            _ => (SecurityState.Unknown, T("Not reported by Windows")),
        };
        return new SecurityCheck(EncryptionId, T("Encryption of the Windows drive"), state, detail)
        {
            Hint = facts switch
            {
                { HomeEdition: false } => SecurityHint.BitLockerPanel,
                { HomeEdition: true, Encryption: DriveEncryption.Off, SecureBoot: false } => SecurityHint.EncryptionNotOffered,
                { HomeEdition: true, Encryption: DriveEncryption.Off, TpmVersion: 0 } => SecurityHint.EncryptionNotOffered,
                _ => SecurityHint.None,
            },
        };
    }

    private static SecurityCheck MemoryIntegrity(bool? on) =>
        new(MemoryIntegrityId, T("Memory integrity"), State(on, SecurityState.Warning), OnOff(on));

    // It only works while Microsoft Defender is the active antivirus, whatever its own switch says.
    // The text does not name the other antivirus: it also goes into the health report to share.
    private static SecurityCheck Ransomware(SecurityFacts facts) => facts.OtherAntivirus
        ? new(RansomwareId, T("Ransomware protection"), SecurityState.Optional, T("Not available with your antivirus")) { Hint = SecurityHint.OtherAntivirus }
        : new(RansomwareId, T("Ransomware protection"), State(facts.ControlledFolders, SecurityState.Optional), OnOff(facts.ControlledFolders));

    private static SecurityCheck RemoteDesktop(bool? open) =>
        new(RemoteDesktopId, T("Remote Desktop"), State(!open, SecurityState.Warning), open switch
        {
            true => T("Open: this PC can be controlled from another one"),
            false => T("Closed"),
            _ => T("Not reported by Windows"),
        });

    private static SecurityCheck Smb1(bool? present) =>
        new(Smb1Id, T("Old SMBv1 file sharing"), State(!present, SecurityState.Warning), present switch
        {
            true => T("Installed"),
            false => T("Not installed"),
            _ => T("Not reported by Windows"),
        });

    private static SecurityCheck Account(bool? admin) =>
        new(AccountId, T("Account used every day"), State(!admin, SecurityState.Optional), admin switch
        {
            true => T("Administrator"),
            false => T("Standard"),
            _ => T("Not reported by Windows"),
        });

    private static SecurityState State(bool? good, SecurityState otherwise) => good switch
    {
        true => SecurityState.Good,
        false => otherwise,
        _ => SecurityState.Unknown,
    };

    private static string OnOff(bool? on) => on switch
    {
        true => T("On"),
        false => T("Off"),
        _ => T("Not reported by Windows"),
    };
}
