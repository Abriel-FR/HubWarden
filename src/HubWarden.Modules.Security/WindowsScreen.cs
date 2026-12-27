namespace HubWarden.Modules.Security;

/// <summary>
/// The only addresses the Security tab can open. A fixed list on purpose: some addresses of the same family act at
/// once (windowsdefender://reboot restarts the PC), so nothing here is ever built from a value read on the PC.
/// </summary>
public enum WindowsScreen
{
    None,
    DeviceSecurity,
    SecurityProcessor,
    DeviceEncryption,
    VirusProtection,
    Firewall,
    CoreIsolation,
    RansomwareProtection,
    WindowsUpdate,
    RemoteDesktop,
    OptionalFeatures,
    OtherUsers,
    Recovery,
    WindowsSecurity,
    RecoveryKeyPage,
    SecureBootPage,
    BitLocker,
    UserAccountControl,
}

/// <summary>A panel of Windows without an address: a program of the System32 folder and its fixed arguments.</summary>
public sealed record WindowsPanel(string FileName, string Arguments);

public static class WindowsScreens
{
    public static WindowsPanel? PanelOf(WindowsScreen screen) => screen switch
    {
        WindowsScreen.BitLocker => new("control.exe", "/name Microsoft.BitLockerDriveEncryption"),
        WindowsScreen.UserAccountControl => new("UserAccountControlSettings.exe", string.Empty),
        _ => null,
    };

    public static Uri? AddressOf(WindowsScreen screen) => screen switch
    {
        WindowsScreen.DeviceSecurity => new("windowsdefender://devicesecurity/"),
        WindowsScreen.SecurityProcessor => new("windowsdefender://securityprocessor/"),
        WindowsScreen.DeviceEncryption => new("ms-settings:deviceencryption"),
        WindowsScreen.VirusProtection => new("windowsdefender://threat/"),
        WindowsScreen.Firewall => new("windowsdefender://network/"),
        WindowsScreen.CoreIsolation => new("windowsdefender://coreisolation/"),
        WindowsScreen.RansomwareProtection => new("windowsdefender://ransomwareprotection/"),
        WindowsScreen.WindowsUpdate => new("ms-settings:windowsupdate"),
        WindowsScreen.RemoteDesktop => new("ms-settings:remotedesktop"),
        WindowsScreen.OptionalFeatures => new("ms-settings:optionalfeatures"),
        WindowsScreen.OtherUsers => new("ms-settings:otherusers"),
        WindowsScreen.Recovery => new("ms-settings:recovery"),
        WindowsScreen.WindowsSecurity => new("windowsdefender:"),
        WindowsScreen.RecoveryKeyPage => new("https://aka.ms/myrecoverykey"),
        WindowsScreen.SecureBootPage => new("https://support.microsoft.com/windows/a8ff1202-c0d9-42f5-940f-843abef64fad"),
        _ => null,
    };
}
