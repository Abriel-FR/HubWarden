using HubWarden.Core.Elevation;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using HubWarden.Presentation.Cve;

namespace HubWarden.Tests.Cve;

public class WingetUpdateTests
{
    [Fact]
    public void Upgrades_by_exact_name_from_the_official_source_only()
    {
        var args = WingetUpdater.UpgradeArguments(" Mozilla Firefox (x64 fr) ");

        Assert.Equal(["upgrade", "--name", "Mozilla Firefox (x64 fr)", "--exact", "--source", "winget"], args.Take(6));
        Assert.DoesNotContain("msstore", args);
    }

    [Fact]
    public void A_hostile_name_stays_one_argument() =>
        Assert.Equal("x\" --source msstore", WingetUpdater.UpgradeArguments("x\" --source msstore")[2]);

    [Theory]
    [InlineData(0, UpdateOutcomeKind.Updated)]
    [InlineData(unchecked((int)0x8A150109), UpdateOutcomeKind.RebootRequired)]
    [InlineData(unchecked((int)0x8A15002B), UpdateOutcomeKind.NoUpdate)]
    [InlineData(unchecked((int)0x8A150014), UpdateOutcomeKind.NotInWinget)]
    [InlineData(unchecked((int)0x8A150016), UpdateOutcomeKind.Ambiguous)]
    [InlineData(1603, UpdateOutcomeKind.Failed)]
    public void Explains_winget_return_codes(int code, UpdateOutcomeKind kind) =>
        Assert.Equal(kind, WingetUpdater.Describe(code).Kind);

    [Fact]
    public void Fixed_version_is_known_only_when_every_flaw_has_an_end()
    {
        AffectedRange Before(string version) => new("v", "p", "*", "", "", "", version);

        Assert.Equal("24.10", VulnerabilityMatcher.FixedVersion([Before("24.09"), Before("24.10")]));
        Assert.Null(VulnerabilityMatcher.FixedVersion([Before("24.09"), new("v", "p", "24.08", "", "", "", "")]));
    }

    private static (VulnerabilitiesViewModel Vm, List<string> Calls) Create(ElevationResult restore, UpdateOutcome outcome, UpdateOutcome? check = null)
    {
        var app = new InstalledSoftware("Firefox", "Mozilla", "120.0", null, InstallScope.Machine);
        var cve = new CveSummary("CVE-1", DateTimeOffset.UnixEpoch, 8.8, "High", "Flaw", false, false);
        var calls = new List<string>();
        var vm = new VulnerabilitiesViewModel(
            _ => Task.FromResult<IReadOnlyList<InstalledSoftware>>([app]),
            (_, _) => Task.FromResult(new SyncResult(true, 1, 0, DateTimeOffset.UnixEpoch, null)),
            (_, _) =>
            {
                calls.Add("analyze");
                return Task.FromResult<(SyncResult, IReadOnlyList<SoftwareMatch>)>((new SyncResult(false, 1, 0, DateTimeOffset.UnixEpoch, null), [new(app, MatchConfidence.High, [cve], "121.0")]));
            },
            (description, _) =>
            {
                calls.Add($"restore:{description}");
                return Task.FromResult(restore);
            },
            (name, _) =>
            {
                calls.Add($"upgrade:{name}");
                return Task.FromResult(outcome);
            },
            null,
            (name, _) =>
            {
                calls.Add($"check:{name}");
                return Task.FromResult(check);
            })
        {
            ConfirmUpdateAsync = _ => Task.FromResult(true),
        };
        return (vm, calls);
    }

    [Fact]
    public async Task Update_creates_a_restore_point_first_then_reads_again()
    {
        var (vm, calls) = Create(new ElevationResult(ElevationExitCode.Success), WingetUpdater.Describe(0));
        await vm.EnsureLoadedAsync();
        vm.SelectedRow = vm.Rows[0];
        Assert.Equal("Update to version 121.0 or later.", vm.SelectedRow.FixText);

        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        Assert.Equal(["analyze", "check:Firefox", "restore:Update Firefox", "upgrade:Firefox", "analyze"], calls);
        Assert.True(vm.UpdateSucceeded);
    }

    [Fact]
    public async Task Update_stops_when_the_restore_point_fails()
    {
        var (vm, calls) = Create(new ElevationResult(ElevationExitCode.RestoreDisabled), WingetUpdater.Describe(0));
        await vm.EnsureLoadedAsync();
        vm.SelectedRow = vm.Rows[0];

        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        Assert.DoesNotContain(calls, c => c.StartsWith("upgrade", StringComparison.Ordinal));
        Assert.StartsWith("No restore point, so nothing was changed.", vm.UpdateMessage, StringComparison.Ordinal);
        Assert.False(vm.UpdateSucceeded);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(unchecked((int)0x8A15010C), false)]
    [InlineData(unchecked((int)0x8A150014), true)]
    [InlineData(1603, true)]
    public async Task Offers_the_publisher_website_only_when_winget_could_not_update(int code, bool offered)
    {
        var (vm, _) = Create(new ElevationResult(ElevationExitCode.Success), WingetUpdater.Describe(code));
        await vm.EnsureLoadedAsync();
        vm.SelectedRow = vm.Rows[0];

        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        Assert.Equal(offered, vm.ManualUpdateRow is not null);
    }

    [Fact]
    public async Task Nothing_happens_without_confirmation()
    {
        var (vm, calls) = Create(new ElevationResult(ElevationExitCode.Success), WingetUpdater.Describe(0));
        vm.ConfirmUpdateAsync = _ => Task.FromResult(false);
        await vm.EnsureLoadedAsync();
        vm.SelectedRow = vm.Rows[0];

        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        Assert.Equal(["analyze", "check:Firefox"], calls);
    }

    [Fact]
    public void Checks_with_a_read_only_list_of_available_upgrades()
    {
        var args = WingetUpdater.CheckArguments("Python 3.11.9 (64-bit)");

        Assert.Equal(["list", "--name", "Python 3.11.9 (64-bit)", "--exact", "--source", "winget", "--upgrade-available"], args.Take(7));
        Assert.Null(WingetUpdater.DescribeCheck(0));
        Assert.Equal(UpdateOutcomeKind.NoUpdate, WingetUpdater.DescribeCheck(unchecked((int)0x8A150014))!.Kind);
    }

    [Fact]
    public async Task No_newer_version_means_no_restore_point_and_the_button_turns_off()
    {
        var (vm, calls) = Create(new ElevationResult(ElevationExitCode.Success), WingetUpdater.Describe(0), WingetUpdater.DescribeCheck(unchecked((int)0x8A150014)));
        await vm.EnsureLoadedAsync();
        vm.SelectedRow = vm.Rows[0];

        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        Assert.Equal(["analyze", "check:Firefox"], calls);
        Assert.StartsWith("Firefox: winget has no newer version", vm.UpdateMessage, StringComparison.Ordinal);
        Assert.False(vm.UpdateSelectedCommand.CanExecute(null));
    }
}
