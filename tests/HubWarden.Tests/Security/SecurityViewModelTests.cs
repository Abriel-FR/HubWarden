using HubWarden.Core.Health;
using HubWarden.Modules.Security;
using HubWarden.Presentation.Security;

namespace HubWarden.Tests.Security;

public sealed class SecurityViewModelTests : IDisposable
{
    private readonly string _guide = Path.Join(Path.GetTempPath(), $"hw-guide-{Guid.NewGuid():N}.html");
    private readonly FakeSystem _system = new();
    private readonly List<Uri> _opened = [];

    public void Dispose() => File.Delete(_guide);

    private sealed class FakeSystem : ISystemInfo
    {
        public SecurityFacts Facts { get; set; } = new()
        {
            SecureBoot = false, Firmware = FirmwareMode.Uefi, TpmVersion = 2, Encryption = DriveEncryption.On,
            MemoryIntegrity = false, ControlledFolders = false, RemoteDesktop = false, Smb1 = false, AdminAccount = true,
        };

        public MachineInfo ReadMachine() => throw new NotSupportedException();

        public IReadOnlyList<SecurityCheck> ReadSecurity() => SecurityRules.Evaluate(Facts, [new SecurityCheck("firewall", "Firewall", SecurityState.Good, "On")]);

        public SecureBootSetup ReadSecureBootSetup() => new(Facts.Firmware, Facts.TpmVersion, Facts.Encryption, Facts.SecureBoot, "ACME <B650>");
    }

    private async Task<SecurityViewModel> OpenAsync()
    {
        var vm = new SecurityViewModel(_system, TimeProvider.System, _guide)
        {
            LaunchAsync = address =>
            {
                _opened.Add(address);
                return Task.FromResult(true);
            },
        };
        await vm.EnsureLoadedAsync();
        return vm;
    }

    private static void Select(SecurityViewModel vm, string id) => vm.SelectedRow = vm.Groups.SelectMany(g => g).Single(r => r.Check.Id == id);

    [Fact]
    public async Task Rows_are_grouped_and_counted()
    {
        var vm = await OpenAsync();

        Assert.Equal(["Startup", "Protection", "Exposure"], vm.Groups.Select(g => g.Name));
        Assert.Equal((9, 5, 2, 2), (vm.TotalCount, vm.GoodCount, vm.TodoCount, vm.OptionalCount));
        Assert.Equal("secureboot", vm.SelectedRow!.Check.Id);

        vm.FilterCommand.Execute("Optional");
        Assert.Equal(["ransomware", "account"], vm.Groups.SelectMany(g => g).Select(r => r.Check.Id));
        vm.FilterCommand.Execute("Optional");
        Assert.Equal(SecurityFilter.All, vm.Filter);
    }

    [Fact]
    public async Task Home_gets_the_same_reading()
    {
        var vm = new SecurityViewModel(_system, TimeProvider.System, _guide);
        IReadOnlyList<SecurityCheck>? seen = null;
        vm.Checked = c => seen = c;

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(vm.TotalCount, seen!.Count);
    }

    [Fact]
    public async Task The_button_opens_the_screen_of_the_row()
    {
        var vm = await OpenAsync();
        Select(vm, "memoryintegrity");

        await vm.ActCommand.ExecuteAsync(null);

        Assert.Equal([WindowsScreens.AddressOf(WindowsScreen.CoreIsolation)!], _opened);
        Assert.False(vm.IsGuideOpen);
    }

    [Fact]
    public async Task Every_button_leads_to_an_address_or_a_panel()
    {
        Assert.All(Enum.GetValues<WindowsScreen>().Where(s => s != WindowsScreen.None), s =>
            Assert.True(WindowsScreens.AddressOf(s) is null != WindowsScreens.PanelOf(s) is null, $"{s}"));

        var vm = await OpenAsync();
        WindowsPanel? panel = null;
        vm.StartPanel = p =>
        {
            panel = p;
            return false;
        };
        _system.Facts = _system.Facts with { HomeEdition = false };
        await vm.CheckCommand.ExecuteAsync(null);
        Select(vm, "encryption");

        await vm.ActCommand.ExecuteAsync(null);

        Assert.Equal(WindowsScreens.PanelOf(WindowsScreen.BitLocker), panel);
        Assert.True(vm.HasError);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task The_bios_opens_only_after_both_confirmations()
    {
        var vm = await OpenAsync();
        await vm.ActCommand.ExecuteAsync(null);
        var guide = vm.Guide!;

        guide.OnlyWindowsConfirmed = true;
        await vm.OpenRecoveryCommand.ExecuteAsync(null);
        Assert.True(guide.MustConfirm);
        Assert.Empty(_opened);

        guide.KeyConfirmed = true;
        await vm.OpenRecoveryCommand.ExecuteAsync(null);
        Assert.Equal([WindowsScreens.AddressOf(WindowsScreen.Recovery)!], _opened);
    }

    [Theory]
    [InlineData(FirmwareMode.Bios)]
    [InlineData(FirmwareMode.Unknown)]
    public async Task A_pc_not_known_to_start_in_uefi_mode_never_gets_the_steps(FirmwareMode firmware)
    {
        _system.Facts = _system.Facts with { Firmware = firmware };
        var vm = await OpenAsync();
        Select(vm, "secureboot");
        await vm.ActCommand.ExecuteAsync(null);
        var guide = vm.Guide!;

        guide.KeyConfirmed = guide.OnlyWindowsConfirmed = true;
        await vm.OpenRecoveryCommand.ExecuteAsync(null);

        Assert.True(guide.IsBlocked);
        Assert.False(guide.CanOpen);
        Assert.Empty(_opened);
    }

    [Theory]
    [InlineData(DriveEncryption.On, true)]
    [InlineData(DriveEncryption.Suspended, true)]
    [InlineData(DriveEncryption.Unknown, true)]
    [InlineData(DriveEncryption.Off, false)]
    public void The_recovery_key_is_asked_unless_the_drive_is_not_encrypted(DriveEncryption encryption, bool asked)
    {
        var guide = new SecureBootGuideViewModel(new SecureBootSetup(FirmwareMode.Uefi, 2, encryption, false, string.Empty)) { OnlyWindowsConfirmed = true };

        Assert.Equal((asked, !asked), (guide.NeedsKey, guide.CanOpen));
    }

    [Fact]
    public async Task The_printed_guide_is_encoded_and_opened()
    {
        var vm = await OpenAsync();
        await vm.ActCommand.ExecuteAsync(null);
        string? file = null;
        vm.OpenFileAsync = path =>
        {
            file = path;
            return Task.FromResult(true);
        };

        await vm.PrintGuideCommand.ExecuteAsync(null);

        var html = await File.ReadAllTextAsync(file!, TestContext.Current.CancellationToken);
        Assert.Contains("ACME &lt;B650&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.All(vm.Guide!.Steps, s => Assert.Contains(System.Net.WebUtility.HtmlEncode(s.Text), html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Closing_the_guide_reads_the_state_again()
    {
        var vm = await OpenAsync();
        await vm.ActCommand.ExecuteAsync(null);
        _system.Facts = _system.Facts with { SecureBoot = true, CertificateStatus = "Updated" };

        await vm.CloseGuideCommand.ExecuteAsync(null);

        Assert.False(vm.IsGuideOpen);
        Assert.Equal(("secureboot", SecurityState.Good), (vm.SelectedRow!.Check.Id, vm.SelectedRow.Check.State));
    }
}
