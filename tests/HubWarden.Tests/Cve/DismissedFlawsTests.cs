using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using HubWarden.Presentation.Cve;

namespace HubWarden.Tests.Cve;

public sealed class DismissedFlawsTests
{
    [Fact]
    public void Dismissals_are_saved_per_program_and_can_be_undone()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Join(folder.FullName, "sub", "dismissed-flaws.txt");
            DismissedFlaws.Load(path).Dismiss("Photos", ["CVE-2022-30168"]);

            var reloaded = DismissedFlaws.Load(path);
            Assert.True(reloaded.IsDismissed("photos", "cve-2022-30168"));
            Assert.False(reloaded.IsDismissed("Photos", "CVE-2026-1"));
            Assert.False(reloaded.IsDismissed("Paint", "CVE-2022-30168"));

            reloaded.Restore("Photos");
            Assert.Equal(0, DismissedFlaws.Load(path).Count);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Not_relevant_hides_the_flaws_until_shown_again()
    {
        var photos = new InstalledSoftware("Photos", "Microsoft Corporation", "26.218", null, InstallScope.Machine);
        var at = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyList<SoftwareMatch> matches = [new(photos, MatchConfidence.Medium, [new CveSummary("CVE-1", at, 7.8, "High", "Flaw", false, false)])];
        var vm = new VulnerabilitiesViewModel(
            _ => Task.FromResult<IReadOnlyList<InstalledSoftware>>([photos]),
            (_, _) => Task.FromResult(new SyncResult(true, 1, 0, at, null)),
            (_, _) => Task.FromResult((new SyncResult(false, 1, 0, at, null), matches)),
            dismissed: DismissedFlaws.InMemory());
        await vm.EnsureLoadedAsync();
        vm.SelectedRow = vm.Rows[0];
        Assert.True(vm.ShowsExploitedCard && !vm.HasExploited);

        vm.DismissSelectedCommand.Execute(null);

        Assert.Equal(0, vm.ToCheckCount);
        Assert.Equal(("Dismissed by you", "Neutral", 1), (vm.SelectedRow!.StatusText, vm.SelectedRow.StatusKind, vm.SelectedRow.DismissedCount));
        Assert.True(vm.RestoreSelectedCommand.CanExecute(null));

        vm.RestoreSelectedCommand.Execute(null);

        Assert.Equal(1, vm.ToCheckCount);
        Assert.Equal("To check: 1 possible flaw", vm.SelectedRow!.StatusText);
    }

    [Fact]
    public async Task Programs_are_not_called_safe_before_the_flaw_lists_are_downloaded()
    {
        var paint = new InstalledSoftware("Paint", "Microsoft Corporation", "1.0", null, InstallScope.Machine);
        DateTimeOffset? updatedAt = null;
        var vm = new VulnerabilitiesViewModel(
            _ => Task.FromResult<IReadOnlyList<InstalledSoftware>>([paint]),
            (_, _) => Task.FromResult(new SyncResult(true, 1, 0, updatedAt, null)),
            (_, _) => Task.FromResult((new SyncResult(false, 0, 0, updatedAt, null), (IReadOnlyList<SoftwareMatch>)[])),
            dismissed: DismissedFlaws.InMemory());

        await vm.EnsureLoadedAsync();
        Assert.Equal(("Not checked yet", "Neutral"), (vm.Rows[0].StatusText, vm.Rows[0].StatusKind));

        updatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(("No known flaw", "Good"), (vm.Rows[0].StatusText, vm.Rows[0].StatusKind));
    }
}
