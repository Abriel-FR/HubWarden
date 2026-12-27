using HubWarden.Core.Elevation;
using HubWarden.Core.Modules;
using HubWarden.Modules.Registry;
using HubWarden.Presentation.Registry;

namespace HubWarden.Tests.Registry;

public sealed class RegistryViewModelTests
{
    private static RegistryIssue Issue(string name, RegistryCategory category, RegistryRisk risk, bool writable = false) => new(
        category, risk, name, "why", "cmd", @"C:\Old\x.exe", writable,
        [new RegistryTarget(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", name, RegistryAction.DeleteValue)]);

    private static RegistryViewModel Create(params RegistryIssue[] issues) =>
        new((_, _) => Task.FromResult<IReadOnlyList<RegistryIssue>>(issues), TimeProvider.System);

    [Fact]
    public async Task Counts_sorts_and_filters_the_findings()
    {
        var vm = Create(
            Issue("Zip", RegistryCategory.Com, RegistryRisk.SafeToRemove),
            Issue("Updater", RegistryCategory.Startup, RegistryRisk.SafeToRemove, writable: true),
            Issue("Shell", RegistryCategory.Persistence, RegistryRisk.ToCheck));

        await vm.EnsureLoadedAsync();

        Assert.Equal(3, vm.IssueCount);
        Assert.Equal(2, vm.SafeCount);
        Assert.Equal(1, vm.ToCheckCount);
        Assert.True(vm.HasHijackable);
        Assert.Equal(["Shell", "Updater", "Zip"], vm.Rows.Select(r => r.Name));
        Assert.Equal("Shell", vm.SelectedRow?.Name);

        vm.FilterCommand.Execute("SafeToRemove");
        Assert.Equal(["Updater", "Zip"], vm.Rows.Select(r => r.Name));

        vm.FilterCommand.Execute("SafeToRemove");
        Assert.Equal(RegistryFilter.All, vm.Filter);

        vm.SearchText = "zip";
        Assert.Equal("Zip", Assert.Single(vm.Rows).Name);
    }

    [Fact]
    public async Task A_clean_registry_says_so()
    {
        var vm = Create();

        await vm.EnsureLoadedAsync();

        Assert.True(vm.IsClean);
        Assert.StartsWith("Nothing to clean", vm.EmptyText, StringComparison.Ordinal);
        Assert.False(vm.HasHijackable);
    }

    [Fact]
    public async Task A_read_error_is_shown_not_thrown()
    {
        var vm = new RegistryViewModel((_, _) => throw new UnauthorizedAccessException("denied"), TimeProvider.System);

        await vm.EnsureLoadedAsync();

        Assert.True(vm.HasError);
        Assert.False(vm.IsClean);
        Assert.Equal("The registry could not be read.", vm.Summary);
    }

    [Fact]
    public void Safe_is_green_and_an_entry_malware_could_use_is_red()
    {
        var safe = Issue("x", RegistryCategory.Startup, RegistryRisk.SafeToRemove);
        var row = new RegistryRowViewModel(safe with { InUserWritableFolder = false });
        Assert.Equal(("Good", "Safe to remove"), (row.StatusKind, row.StatusText));
        row = new RegistryRowViewModel(safe with { InUserWritableFolder = true });
        Assert.Equal(("Critical", "Exposed"), (row.StatusKind, row.StatusText));
    }

    [Fact]
    public void To_check_is_amber()
    {
        var row = new RegistryRowViewModel(Issue("x", RegistryCategory.Persistence, RegistryRisk.ToCheck));
        Assert.Equal("Warning", row.StatusKind);
        Assert.Equal("To check", row.StatusText);
    }

    [Fact]
    public async Task Progress_messages_reach_the_summary()
    {
        var vm = new RegistryViewModel(
            (progress, _) =>
            {
                progress?.Report(new ScanProgress(10, "Checking services and drivers..."));
                return Task.FromResult<IReadOnlyList<RegistryIssue>>([]);
            },
            TimeProvider.System);

        await vm.EnsureLoadedAsync();

        Assert.Contains("nothing to clean", vm.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_sure_orphans_are_ticked_and_only_fingerprints_are_sent()
    {
        var sent = new List<string>();
        var calls = 0;
        var issues = new List<RegistryIssue>
        {
            Issue("OldApp", RegistryCategory.Startup, RegistryRisk.SafeToRemove),
            Issue("OldSvc", RegistryCategory.Services, RegistryRisk.ToCheck),
        };
        var vm = new RegistryViewModel(
            (_, _) =>
            {
                calls++;
                return Task.FromResult<IReadOnlyList<RegistryIssue>>(calls == 1 ? issues : []);
            },
            TimeProvider.System,
            (ids, _) =>
            {
                sent.AddRange(ids);
                return Task.FromResult(new ElevationResult(ElevationExitCode.Success));
            })
        {
            ConfirmFixAsync = (count, toCheck) => Task.FromResult(count == 1 && toCheck == 0),
        };

        await vm.EnsureLoadedAsync();
        Assert.Equal(1, vm.CheckedCount);
        Assert.Equal("Remove 1 entry", vm.FixLabel);

        await vm.FixCommand.ExecuteAsync(null);

        Assert.Equal([issues[0].FixId], sent);
        Assert.Equal(FixResultKind.Success, vm.FixResult);
        Assert.Equal(2, calls);
        Assert.True(vm.IsClean);
    }

    [Fact]
    public async Task Nothing_happens_without_confirmation_and_a_declined_uac_changes_nothing()
    {
        var fixes = 0;
        var vm = new RegistryViewModel(
            (_, _) => Task.FromResult<IReadOnlyList<RegistryIssue>>([Issue("OldApp", RegistryCategory.Startup, RegistryRisk.SafeToRemove)]),
            TimeProvider.System,
            (_, _) =>
            {
                fixes++;
                return Task.FromResult(new ElevationResult(ElevationExitCode.UserCancelled));
            })
        {
            ConfirmFixAsync = (_, _) => Task.FromResult(false),
        };
        await vm.EnsureLoadedAsync();

        await vm.FixCommand.ExecuteAsync(null);
        Assert.Equal(0, fixes);

        vm.ConfirmFixAsync = (_, _) => Task.FromResult(true);
        await vm.FixSelectedCommand.ExecuteAsync(null);
        Assert.Equal(1, fixes);
        Assert.Equal(FixResultKind.Warning, vm.FixResult);
        Assert.Equal(1, vm.IssueCount);
    }

    [Fact]
    public async Task A_backup_is_restored_by_id_after_confirmation()
    {
        var backup = new RegistryBackup("20261216-230501", DateTimeOffset.UnixEpoch, "1 entry removed: OldApp", @"C:\x.reg");
        string? restored = null;
        var vm = new RegistryViewModel(
            (_, _) => Task.FromResult<IReadOnlyList<RegistryIssue>>([]),
            TimeProvider.System,
            null,
            () => [backup],
            (id, _) =>
            {
                restored = id;
                return Task.FromResult(new ElevationResult(ElevationExitCode.Success));
            })
        {
            ConfirmRestoreAsync = _ => Task.FromResult(true),
        };

        vm.LoadBackups();
        Assert.True(vm.HasBackups);
        await vm.RestoreCommand.ExecuteAsync(vm.Backups[0]);

        Assert.Equal("20261216-230501", restored);
        Assert.Equal(FixResultKind.Success, vm.FixResult);
    }
}
