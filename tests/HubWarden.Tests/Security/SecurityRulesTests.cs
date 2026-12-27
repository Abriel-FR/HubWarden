using HubWarden.Core.Health;
using HubWarden.Modules.Security;

namespace HubWarden.Tests.Security;

public sealed class SecurityRulesTests
{
    // These act at once instead of opening a page.
    private static readonly string[] Acting = ["reboot", "scan", "enable", "update/", "freshstart"];
    private static readonly string[] Schemes = ["ms-settings", "windowsdefender", "https"];
    private static readonly string[] FromWindows = ["uac", "updates", "firewall", "antivirus"];

    private static SecurityCheck Check(string id, SecurityFacts facts) =>
        SecurityRules.Evaluate(facts, []).Single(c => c.Id == id);

    [Fact]
    public void What_windows_does_not_say_is_never_a_problem() =>
        Assert.All(SecurityRules.Evaluate(new SecurityFacts(), []), c => Assert.Equal(SecurityState.Unknown, c.State));

    [Fact]
    public void Checks_come_in_the_order_of_the_tab()
    {
        SecurityCheck[] windows = [.. FromWindows.Select(id => new SecurityCheck(id, id, SecurityState.Good, "On"))];

        Assert.Equal(SecurityRules.Order, SecurityRules.Evaluate(new SecurityFacts(), windows).Select(c => c.Id));
    }

    [Theory]
    [InlineData(true, "Updated", FirmwareMode.Uefi, SecurityState.Good, false)]
    [InlineData(true, null, FirmwareMode.Uefi, SecurityState.Good, false)]
    [InlineData(true, "NotStarted", FirmwareMode.Uefi, SecurityState.Warning, true)]
    [InlineData(true, "InProgress", FirmwareMode.Uefi, SecurityState.Warning, true)]
    [InlineData(false, "NotStarted", FirmwareMode.Uefi, SecurityState.Warning, false)]
    [InlineData(false, null, FirmwareMode.Bios, SecurityState.Optional, false)]
    [InlineData(null, null, FirmwareMode.Bios, SecurityState.Optional, false)]
    [InlineData(null, null, FirmwareMode.Uefi, SecurityState.Unknown, false)]
    public void Secure_boot(bool? on, string? certificates, FirmwareMode firmware, SecurityState expected, bool oldCertificates)
    {
        var check = Check(SecurityRules.SecureBootId, new SecurityFacts { SecureBoot = on, CertificateStatus = certificates, Firmware = firmware });

        Assert.Equal((expected, oldCertificates), (check.State, check.OldCertificates));
    }

    [Theory]
    [InlineData(DriveEncryption.On, false, SecurityState.Good)]
    [InlineData(DriveEncryption.Suspended, false, SecurityState.Warning)]
    [InlineData(DriveEncryption.Off, true, SecurityState.Warning)]
    [InlineData(DriveEncryption.Off, false, SecurityState.Optional)]
    public void An_unencrypted_drive_only_counts_on_a_laptop(DriveEncryption encryption, bool battery, SecurityState expected) =>
        Assert.Equal(expected, Check(SecurityRules.EncryptionId, new SecurityFacts { Encryption = encryption, HasBattery = battery }).State);

    [Theory]
    [InlineData(0, SecurityState.Warning)]
    [InlineData(1, SecurityState.Optional)]
    [InlineData(2, SecurityState.Good)]
    public void Tpm(int version, SecurityState expected) =>
        Assert.Equal(expected, Check(SecurityRules.TpmId, new SecurityFacts { TpmVersion = version }).State);

    [Fact]
    public void Everything_open_or_off()
    {
        var facts = new SecurityFacts { MemoryIntegrity = false, ControlledFolders = false, RemoteDesktop = true, Smb1 = true, AdminAccount = true };

        Assert.Equal(SecurityState.Warning, Check(SecurityRules.MemoryIntegrityId, facts).State);
        Assert.Equal(SecurityState.Optional, Check(SecurityRules.RansomwareId, facts).State);
        Assert.Equal(SecurityState.Warning, Check(SecurityRules.RemoteDesktopId, facts).State);
        Assert.Equal(SecurityState.Warning, Check(SecurityRules.Smb1Id, facts).State);
        Assert.Equal(SecurityState.Optional, Check(SecurityRules.AccountId, facts).State);
    }

    [Fact]
    public void Everything_closed_or_on()
    {
        var facts = new SecurityFacts { MemoryIntegrity = true, ControlledFolders = true, RemoteDesktop = false, Smb1 = false, AdminAccount = false };

        Assert.All(
            [SecurityRules.MemoryIntegrityId, SecurityRules.RansomwareId, SecurityRules.RemoteDesktopId, SecurityRules.Smb1Id, SecurityRules.AccountId],
            id => Assert.Equal(SecurityState.Good, Check(id, facts).State));
    }

    [Fact]
    public void Only_windows_settings_and_two_microsoft_pages_can_be_opened()
    {
        var addresses = Enum.GetValues<WindowsScreen>().Select(WindowsScreens.AddressOf).OfType<Uri>().ToList();

        Assert.All(addresses, a => Assert.Contains(a.Scheme, Schemes));
        Assert.Equal(["aka.ms", "support.microsoft.com"], addresses.Where(a => a.Scheme == "https").Select(a => a.Host));
        Assert.DoesNotContain(addresses.Where(a => a.Scheme == "windowsdefender"), a => Acting.Any(w => a.OriginalString.Contains(w, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(
            [new("control.exe", "/name Microsoft.BitLockerDriveEncryption"), new WindowsPanel("UserAccountControlSettings.exe", string.Empty)],
            Enum.GetValues<WindowsScreen>().Select(WindowsScreens.PanelOf).OfType<WindowsPanel>());
    }

    [Fact]
    public void Every_point_to_improve_says_what_to_do()
    {
        Assert.All(SecurityRules.Order, id =>
        {
            var advice = SecurityAdvice.For(new SecurityCheck(id, id, SecurityState.Warning, "Off"));
            Assert.NotEmpty(advice.What);
            Assert.NotEmpty(advice.Why);
            Assert.True(advice.OpensGuide || advice.Screen != WindowsScreen.None || advice.Note.Length > 0, id);
        });
        Assert.True(SecurityAdvice.For(new SecurityCheck("secureboot", "Secure Boot", SecurityState.Optional, "Old BIOS")).OpensGuide);
        Assert.False(SecurityAdvice.For(new SecurityCheck("secureboot", "Secure Boot", SecurityState.Warning, "On") { OldCertificates = true }).OpensGuide);
    }

    [Theory]
    [InlineData(false, false, DriveEncryption.Off, SecurityHint.BitLockerPanel)]
    [InlineData(true, false, DriveEncryption.Off, SecurityHint.EncryptionNotOffered)]
    [InlineData(true, false, DriveEncryption.On, SecurityHint.None)]
    [InlineData(true, true, DriveEncryption.Off, SecurityHint.None)]
    [InlineData(null, false, DriveEncryption.Off, SecurityHint.None)]
    public void Encryption_opens_the_screen_its_edition_has(bool? home, bool secureBoot, DriveEncryption encryption, SecurityHint expected) =>
        Assert.Equal(expected, Check(SecurityRules.EncryptionId, new SecurityFacts { HomeEdition = home, SecureBoot = secureBoot, TpmVersion = 2, Encryption = encryption }).Hint);

    [Fact]
    public void Ransomware_protection_does_nothing_next_to_another_antivirus()
    {
        var check = Check(SecurityRules.RansomwareId, new SecurityFacts { ControlledFolders = true, OtherAntivirus = true });

        Assert.Equal((SecurityState.Optional, "Not available with your antivirus", SecurityHint.OtherAntivirus), (check.State, check.Detail, check.Hint));
    }

    [Theory]
    [InlineData(0x41000, true)]
    [InlineData(0x42000, true)]
    [InlineData(0x40000, false)]
    public void Only_a_running_antivirus_replaces_defender(int state, bool expected) => Assert.Equal(expected, AntivirusProducts.AnyActive([("Avast", state)]));
}
