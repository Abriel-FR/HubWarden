using HubWarden.Core.Health;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using HubWarden.Presentation.Cve;
using HubWarden.Presentation.Home;

namespace HubWarden.Tests.Home;

public sealed class HomeViewModelTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
    private readonly string _cache = Path.Join(Path.GetTempPath(), $"hw-health-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_cache);

    private sealed class FakeSystem : ISystemInfo
    {
        public MachineInfo ReadMachine() => new("DESKTOP-1", "Windows 11 Pro 24H2", "Ryzen 7", "RTX 4070", 34359738368, [new DiskSpace(@"C:\", 500_000_000_000, 200_000_000_000)],
            Threads: 16, CpuMhz: 4200, GraphicsMemoryBytes: 12_884_901_888, GraphicsDriver: "32.0.15.6094");

        public LiveLoad ReadLoad() => new(18.4, 7);

        public IReadOnlyList<SecurityCheck> ReadSecurity() =>
        [
            new("antivirus", "Antivirus", SecurityState.Good, "On"),
            new("uac", "User Account Control", SecurityState.Unknown, "Not reported"),
        ];
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class MovingClock : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => Current;
    }

    private static HomeChecks Checks(Action? onDisk = null, bool registryFails = false) => new(
        _ => Task.FromResult(new DriverHealth(Now, 43, 0, 2)),
        _ => registryFails ? throw new UnauthorizedAccessException() : Task.FromResult(new RegistryHealth(Now, 12, 1, 0)),
        _ => Task.FromResult(new VulnerabilityHealth(Now, Now, 2, 1, 3, [new FlawItem("7-Zip", "CVE-2026-1", "CRITICAL", "Code execution", false)])),
        (_, _) =>
        {
            onDisk?.Invoke();
            return Task.FromResult(new DiskHealth(Now, @"C:\", 300_000_000_000, 500_000_000_000, [new FolderSize(@"C:\Users", 120_000_000_000)]));
        });

    [Fact]
    public async Task A_reading_of_the_security_tab_updates_home_and_shows_the_points_to_improve_first()
    {
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache);
        await vm.EnsureLoadedAsync();
        var before = vm.Areas[4].Score;

        vm.ApplySecurity([.. SecurityRules.Order.Select(id => new SecurityCheck(id, id, id switch
        {
            SecurityRules.Smb1Id => SecurityState.Warning,
            SecurityRules.AccountId or SecurityRules.RansomwareId => SecurityState.Optional,
            _ => SecurityState.Good,
        }, string.Empty))]);

        Assert.Equal((12, 6), (vm.SecurityChecks.Count, vm.SecurityTiles.Count));
        Assert.Equal(SecurityRules.Smb1Id, vm.SecurityTiles[0].Check.Id);
        Assert.Equal("1 point to improve · 9 in place", vm.Areas[4].Note);
        Assert.Equal((100, 90), (before, vm.Areas[4].Score));
    }

    [Fact]
    public async Task The_ring_has_one_sector_per_area_with_its_score_colour_and_reason()
    {
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache);
        Assert.All(vm.Areas, a => Assert.Equal(("Neutral", "–"), (a.Kind, a.ScoreText)));

        await vm.EnsureLoadedAsync();

        Assert.Equal(["disk", "drivers", "cve", "registry", "security"], vm.Areas.Select(a => a.Id));
        Assert.Equal("43 drivers", vm.Areas[1].Note);
        Assert.Equal(100, vm.Areas[1].Score);
        Assert.Equal(("Critical", "2 programs to update · 1 exploited"), (vm.Areas[2].Kind, vm.Areas[2].Note));
        Assert.Equal("12 safe to remove · 1 to check", vm.Areas[3].Note);
        Assert.Equal("1 in place", vm.Areas[4].Note);
    }

    [Fact]
    public async Task Largest_folders_mix_the_system_drive_with_other_drives_scanned_in_the_Disk_tab()
    {
        var history = _cache + ".folders";
        try
        {
            FolderHistory.Record(history, new DriveFolders(@"D:\", Now, [new FolderSize(@"D:\Games", 200_000_000_000)]));
            var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache, history);

            await vm.EnsureLoadedAsync();

            Assert.Equal(["D:", "C:"], vm.TopFolders.Select(f => f.Drive));
            Assert.Contains(FolderHistory.Load(history), d => d.Root == @"C:\");
        }
        finally
        {
            File.Delete(history);
        }
    }

    [Fact]
    public async Task The_first_opening_runs_every_check_and_saves_the_cache()
    {
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache);

        await vm.EnsureLoadedAsync();

        Assert.Equal("DESKTOP-1 · Windows 11 Pro 24H2 · Last check just now", vm.Subtitle);
        Assert.Equal("32 GB", vm.Memory);
        Assert.Equal("4.2 GHz · 16 threads", vm.ProcessorDetail);
        Assert.Equal("12 GB VRAM", vm.GraphicsDetail);
        vm.ApplyLoad(vm.ReadLoad());
        Assert.Equal("Load 18 % · 4.2 GHz", vm.ProcessorDetail);
        Assert.Equal("Load 7 % · 12 GB VRAM", vm.GraphicsDetail);
        Assert.Equal(7, vm.GpuPercent);
        Assert.Equal(43, vm.Snapshot.Drivers?.Total);
        Assert.Equal(12, vm.Snapshot.Registry?.Safe);
        Assert.Equal("Actively exploited flaw", vm.VulnerabilityState);
        Assert.Equal("Critical", vm.VulnerabilityKind);
        Assert.Equal("Users", Assert.Single(vm.TopFolders).Name);
        Assert.Equal("C:", Assert.Single(vm.TopFolders).Drive);
        Assert.Equal("Critical", Assert.Single(vm.LatestFlaws).Kind);
        // Exploited flaw 15 + other vulnerable program 5 + 12 registry leftovers 2.
        Assert.Equal("78", vm.ScoreText);
        Assert.Equal("Warning", vm.ScoreKind);
        Assert.Equal("3 actions would bring you to 100.", vm.ScoreDetail);
        Assert.Equal(["Good", "Neutral"], vm.SecurityChecks.Select(c => c.Kind));
        Assert.True(File.Exists(_cache));
        Assert.Equal(43, HealthStore.Load(_cache).Drivers?.Total);
    }

    [Fact]
    public async Task A_cached_page_opens_without_running_checks()
    {
        HealthStore.Save(_cache, new HealthSnapshot(Drivers: new DriverHealth(Now.AddDays(-3), 40, 1, 0)));
        var diskRuns = 0;
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(() => diskRuns++), _cache);

        await vm.EnsureLoadedAsync();

        Assert.Equal(0, diskRuns);
        Assert.Equal(40, vm.Snapshot.Drivers?.Total);
        Assert.Equal("Device problem", vm.DriverState);
        Assert.Contains("3 days ago", vm.Subtitle, StringComparison.Ordinal);
        Assert.Equal("Not checked yet", vm.RegistryState);
    }

    [Fact]
    public async Task A_failing_check_keeps_its_previous_result_and_the_others_run()
    {
        HealthStore.Save(_cache, new HealthSnapshot(Registry: new RegistryHealth(Now.AddDays(-1), 5, 0, 0)));
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(registryFails: true), _cache);
        await vm.EnsureLoadedAsync();

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(5, vm.Snapshot.Registry?.Safe);
        Assert.Equal(43, vm.Snapshot.Drivers?.Total);
        Assert.False(vm.IsRefreshing);
    }

    [Theory]
    [InlineData(DriveHealthState.Healthy, "Healthy", "OK", "Good", "100")]
    [InlineData(DriveHealthState.NotReported, "Not reported", "OK", "Good", "100")]
    [InlineData(DriveHealthState.Watch, "D: worth watching", "Worth watching", "Warning", "95")]
    [InlineData(DriveHealthState.Critical, "D: serious problem", "Back up now", "Critical", "75")]
    public async Task Drive_health_is_read_at_opening_and_alerts_only_when_needed(DriveHealthState state, string value, string pill, string kind, string score)
    {
        HealthStore.Save(_cache, new HealthSnapshot(Disk: new DiskHealth(Now, @"C:\", 1, 2, [])));
        var least = state == DriveHealthState.NotReported ? state : DriveHealthState.Healthy;
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache, drives: () =>
            [new(@"C:\", least, "x"), new(@"D:\", state, "y")]);

        await vm.EnsureLoadedAsync();

        Assert.Equal(value, vm.DriveHealthValue);
        Assert.Equal(pill, vm.DiskState);
        Assert.Equal(kind, vm.DiskKind);
        Assert.Equal(kind, vm.TabKinds["disk"]);
        Assert.Equal(score, vm.ScoreText);
        Assert.Equal("C: x\nD: y", vm.DriveHealthDetail);
    }

    [Fact]
    public async Task Drive_health_is_saved_and_a_failing_reading_does_not_stop_the_page()
    {
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache, drives: () => [new(@"C:\", DriveHealthState.Watch, "x")]);
        await vm.EnsureLoadedAsync();
        Assert.Equal(DriveHealthState.Watch, HealthStore.Load(_cache).Drives?.Worst);

        vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache, drives: () => throw new IOException());
        await vm.EnsureLoadedAsync();
        Assert.Equal("C: worth watching", vm.DriveHealthValue);
    }

    [Fact]
    public void A_damaged_cache_means_no_results()
    {
        File.WriteAllText(_cache, "{ not json");
        Assert.Null(HealthStore.Load(_cache).Drivers);
    }

    [Fact]
    public void Vulnerability_summary_counts_sure_matches_and_skips_dismissed_flaws()
    {
        static CveSummary Cve(string id, double score, bool kev) => new(id, Now, score, score >= 9 ? "CRITICAL" : "HIGH", "x", kev, false);
        var zip = new InstalledSoftware("7-Zip", "Igor Pavlov", "23.01", null, InstallScope.Machine);
        var tool = new InstalledSoftware("Tool", "Vendor", "1.0", null, InstallScope.Machine);
        var photos = new InstalledSoftware("Photos", "Microsoft", "1.0", null, InstallScope.Machine);
        var dismissed = DismissedFlaws.InMemory();
        dismissed.Dismiss("Photos", ["CVE-3"]);
        SoftwareMatch[] matches =
        [
            new(zip, MatchConfidence.High, [Cve("CVE-1", 7.5, false), Cve("CVE-2", 9.8, true)]),
            new(tool, MatchConfidence.Medium, [Cve("CVE-4", 5, false)]),
            new(photos, MatchConfidence.High, [Cve("CVE-3", 8, false)]),
        ];

        var health = HomeSources.Summarize(Now, Now, matches, dismissed);

        Assert.Equal(1, health.Programs);
        Assert.Equal(1, health.Exploited);
        Assert.Equal(1, health.ToCheck);
        Assert.Equal(["CVE-2", "CVE-1"], health.Latest.Select(f => f.CveId));
    }

    [Fact]
    public async Task A_search_in_the_Vulnerabilities_tab_updates_Home_and_its_cache()
    {
        HealthStore.Save(_cache, new HealthSnapshot(
            Drivers: new DriverHealth(Now, 40, 0, 0),
            Vulnerabilities: new VulnerabilityHealth(Now, null, 0, 0, 0, [])));
        var home = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache);
        await home.EnsureLoadedAsync();
        Assert.Equal("Database not downloaded", home.VulnerabilityState);

        var zip = new InstalledSoftware("7-Zip", "Igor Pavlov", "23.01", null, InstallScope.Machine);
        IReadOnlyList<SoftwareMatch> matches = [new(zip, MatchConfidence.High, [new CveSummary("CVE-1", Now, 9.8, "CRITICAL", "x", true, false)])];
        var tab = new VulnerabilitiesViewModel(
            _ => Task.FromResult<IReadOnlyList<InstalledSoftware>>([zip]),
            (_, _) => Task.FromResult(new SyncResult(true, 1, 1, Now, null)),
            (_, _) => Task.FromResult((new SyncResult(false, 1, 1, Now, null), matches)))
        {
            Compared = home.ApplyVulnerabilities,
        };
        await tab.CheckCommand.ExecuteAsync(null);

        Assert.Equal("Actively exploited flaw", home.VulnerabilityState);
        Assert.Equal("Critical", home.TabKinds["cve"]);
        Assert.Equal(1, HealthStore.Load(_cache).Vulnerabilities?.Exploited);
        Assert.Equal(40, HealthStore.Load(_cache).Drivers?.Total);

        tab.SelectedRow = tab.Rows[0];
        tab.DismissSelectedCommand.Execute(null);
        Assert.Equal("No known flaw", home.VulnerabilityState);
    }

    [Fact]
    public async Task A_result_found_in_a_tab_during_a_refresh_is_kept()
    {
        var clock = new MovingClock();
        HomeViewModel home = null!;
        var checks = Checks() with
        {
            Vulnerabilities = _ =>
            {
                // The tab finishes its download while Home still compares without a database.
                clock.Current = Now.AddMinutes(1);
                home.ApplyVulnerabilities(Now, [], DismissedFlaws.InMemory());
                return Task.FromResult(new VulnerabilityHealth(Now, null, 0, 0, 0, []));
            },
        };
        home = new HomeViewModel(new FakeSystem(), clock, checks, _cache);

        await home.EnsureLoadedAsync();

        Assert.Equal("No known flaw", home.VulnerabilityState);
        Assert.Equal(43, home.Snapshot.Drivers?.Total);
    }

    [Fact]
    public void A_result_found_before_the_cache_is_read_does_not_erase_it()
    {
        HealthStore.Save(_cache, new HealthSnapshot(Drivers: new DriverHealth(Now, 40, 0, 0)));
        var home = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache);

        home.ApplyRegistry([]);

        Assert.Equal("Clean", home.RegistryState);
        Assert.Equal(40, HealthStore.Load(_cache).Drivers?.Total);
    }

    [Fact]
    public async Task Tab_links_go_through_the_window()
    {
        string? opened = null;
        var vm = new HomeViewModel(new FakeSystem(), new FixedClock(), Checks(), _cache) { Navigate = id => opened = id };
        await vm.EnsureLoadedAsync();

        vm.OpenTabCommand.Execute("registry");

        Assert.Equal("registry", opened);
    }
}

public sealed class FolderRowTests
{
    [Theory]
    [InlineData(@"C:\Users", "C:")]
    [InlineData(@"d:\Games\Steam", "D:")]
    [InlineData(@"\\server\share", "")]
    [InlineData("", "")]
    public void Drive_IsTheLetterOfThePath(string path, string drive)
    {
        var row = new HubWarden.Presentation.Home.FolderRow(path, "1 GB", 100);
        Assert.Equal(drive, row.Drive);
        Assert.Equal(drive.Length > 0, row.HasDrive);
    }
}
