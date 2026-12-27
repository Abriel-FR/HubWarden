using System.Runtime.InteropServices;
using System.Security.Principal;
using HubWarden.Core.Health;
using HubWarden.Core.Logging;
using Microsoft.Win32;

namespace HubWarden.Platform;

/// <summary>
/// Reads the raw values behind the Security tab. No admin rights, no change, nothing sent.
/// Each value is read apart: one that fails is unknown and does not stop the others.
/// </summary>
internal static partial class SecurityFactsReader
{
    private const string AdministratorsSid = "S-1-5-32-544";

    public static SecurityFacts Read() => new()
    {
        SecureBoot = SecureBoot(),
        CertificateStatus = Try("certificates", () => Value(@"SYSTEM\CurrentControlSet\Control\SecureBoot\Servicing", "UEFICA2023Status") as string),
        Firmware = Try("firmware", Firmware),
        TpmVersion = Try("tpm", TpmVersion),
        Encryption = Try("encryption", Encryption),
        HasBattery = Try("battery", HasBattery),
        MemoryIntegrity = Try("memory integrity", MemoryIntegrity),
        ControlledFolders = Try("controlled folders", ControlledFolders),
        RemoteDesktop = Try("remote desktop", RemoteDesktop),
        Smb1 = Try("smb1", Smb1),
        AdminAccount = Try("account", IsAdminAccount),
        HomeEdition = Try("edition", HomeEdition),
    };

    public static SecureBootSetup ReadSetup() => new(
        Try("firmware", Firmware),
        Try("tpm", TpmVersion),
        Try("encryption", Encryption),
        SecureBoot(),
        Try("board", Board) ?? string.Empty);

    private static T? Try<T>(string what, Func<T?> read)
    {
        try
        {
            return read();
        }
#pragma warning disable CA1031 // Shown as "Not reported by Windows" instead of losing the whole page.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("security", $"{what} not read", e);
            return default;
        }
    }

    private static bool? SecureBoot() => Try("secure boot", () => Flag(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled"));

    private static FirmwareMode Firmware() => GetFirmwareType(out var type) ? type switch
    {
        1 => FirmwareMode.Bios,
        2 => FirmwareMode.Uefi,
        _ => FirmwareMode.Unknown,
    } : FirmwareMode.Unknown;

    private static int? TpmVersion()
    {
        const uint notFound = 0x8028400F; // TBS_E_TPM_NOT_FOUND
        var info = new TpmDeviceInfo { StructVersion = 1 };
        return Tbsi_GetDeviceInfo((uint)Marshal.SizeOf<TpmDeviceInfo>(), ref info) switch
        {
            0 => (int)info.TpmVersion,
            notFound => 0,
            _ => null,
        };
    }

    // The value File Explorer shows for the drive. Microsoft does not document its numbers, and asking BitLocker
    // itself needs admin rights: any number not listed here is unknown.
    private static DriveEncryption Encryption()
    {
        var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        if (PSGetPropertyKeyFromName("System.Volume.BitLockerProtection", out var key) != 0
            || SHCreateItemFromParsingName(drive, 0, typeof(IShellItem2).GUID, out var item) != 0)
        {
            return DriveEncryption.Unknown;
        }

        return item.GetInt32(key, out var value) != 0 ? DriveEncryption.Unknown : value switch
        {
            1 or 3 => DriveEncryption.On, // on, or being encrypted
            2 or 4 => DriveEncryption.Off, // off, or being decrypted
            5 => DriveEncryption.Suspended,
            _ => DriveEncryption.Unknown,
        };
    }

    private static bool HasBattery()
    {
        const byte none = 128;
        const byte unknown = 255;
        return GetSystemPowerStatus(out var power) && power.BatteryFlag != unknown && (power.BatteryFlag & none) == 0;
    }

    // What Windows runs now, not only what is configured (a restart may be pending).
    private static bool? MemoryIntegrity()
    {
        const int codeIntegrityInformation = 103;
        const uint kernelCodeIntegrityEnabled = 0x400; // CODEINTEGRITY_OPTION_HVCI_KMCI_ENABLED
        var info = new CodeIntegrityInformation { Length = (uint)Marshal.SizeOf<CodeIntegrityInformation>() };
        return NtQuerySystemInformation(codeIntegrityInformation, ref info, info.Length, out _) == 0
            ? (info.Options & kernelCodeIntegrityEnabled) != 0
            : null;
    }

    private static bool? ControlledFolders()
    {
        const string folders = @"Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access";
        const string name = "EnableControlledFolderAccess";
        var value = Value($@"SOFTWARE\Policies\Microsoft\{folders}", name) ?? Value($@"SOFTWARE\Microsoft\{folders}", name);
        return value is int mode ? mode == 1 : KeyExists(@"SOFTWARE\Microsoft\Windows Defender") ? false : null;
    }

    private static bool? RemoteDesktop()
    {
        const string name = "fDenyTSConnections";
        var denied = Flag(@"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services", name) ?? Flag(@"SYSTEM\CurrentControlSet\Control\Terminal Server", name);
        return !denied;
    }

    // The client and server drivers only exist when the "SMB 1.0/CIFS" Windows feature is installed.
    private static bool? Smb1()
    {
        const string services = @"SYSTEM\CurrentControlSet\Services\";
        const int disabled = 4;
        bool Runs(string driver) => Value(services + driver, "Start") is int start && start != disabled
            && File.Exists(Path.Join(Environment.SystemDirectory, "drivers", driver + ".sys"));
        return Runs("mrxsmb10") || Runs("srv");
    }

    // With UAC, an administrator's everyday token holds the Administrators group as "deny only".
    private static bool? IsAdminAccount()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Claims.Any(c => c.Value == AdministratorsSid);
    }

    // "Core", "CoreCountrySpecific"... are the editions sold as Home.
    private static bool? HomeEdition() =>
        Value(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") is string { Length: > 0 } edition
            ? edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase)
            : null;

    private static string? Board()
    {
        const string bios = @"HARDWARE\DESCRIPTION\System\BIOS";
        string[] parts = [Value(bios, "BaseBoardManufacturer") as string ?? string.Empty, Value(bios, "BaseBoardProduct") as string ?? string.Empty];
        return string.Join(' ', parts.Select(p => p.Trim()).Where(p => p.Length > 0));
    }

    private static bool? Flag(string path, string name) => Value(path, name) is int value ? value != 0 : null;

    private static object? Value(string path, string name)
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hive.OpenSubKey(path);
        return key?.GetValue(name);
    }

    private static bool KeyExists(string path)
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hive.OpenSubKey(path);
        return key is not null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TpmDeviceInfo
    {
        public uint StructVersion;
        public uint TpmVersion;
        public uint InterfaceType;
        public uint ImplementationRevision;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CodeIntegrityInformation
    {
        public uint Length;
        public uint Options;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFirmwareType(out uint type);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);

    [LibraryImport("tbs.dll")]
    private static partial uint Tbsi_GetDeviceInfo(uint size, ref TpmDeviceInfo info);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQuerySystemInformation(int informationClass, ref CodeIntegrityInformation info, uint length, out uint returned);

    [LibraryImport("propsys.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PSGetPropertyKeyFromName(string name, out PropertyKey key);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid interfaceId, out IShellItem2 item);

    /// <summary>Only GetInt32 is called; the methods before it keep the slots of shobjidl_core.h in order.</summary>
    [System.Runtime.InteropServices.Marshalling.GeneratedComInterface]
    [Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
    internal partial interface IShellItem2
    {
        void BindToHandler();

        void GetParent();

        void GetDisplayName();

        void GetAttributes();

        void Compare();

        void GetPropertyStore();

        void GetPropertyStoreWithCreateObject();

        void GetPropertyStoreForKeys();

        void GetPropertyDescriptionList();

        void Update();

        void GetProperty();

        void GetClsid();

        void GetFileTime();

        [PreserveSig]
        int GetInt32(in PropertyKey key, out int value);
    }
}
