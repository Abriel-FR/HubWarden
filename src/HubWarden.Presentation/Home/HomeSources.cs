using HubWarden.Core.Health;
using HubWarden.Core.Modules;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Drivers;
using HubWarden.Modules.Registry;
using HubWarden.Presentation.Disk;

namespace HubWarden.Presentation.Home;

/// <summary>
/// Local checks behind the home page. They reuse each tab's own module and never use the network:
/// the vulnerability card compares with the database last downloaded from the Security tab.
/// </summary>
public static class HomeSources
{
    public const int LatestFlaws = 5;

    /// <summary>Health of every listed drive (same reading and words as the Storage tab).</summary>
    public static IReadOnlyList<DriveHealthItem> ReadDrives(IDriveHealthReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var roots = DriveCatalog.GetDrives().Select(d => d.RootPath).ToList();
        var health = reader.Read(roots);
        return roots
            .Select(r => (Root: r, Health: health.GetValueOrDefault(r, DriveHealth.NotReported)))
            .Select(d => new DriveHealthItem(d.Root, d.Health.State, DriveHealthText.Line(d.Health)))
            .ToList();
    }

    public static async Task<DriverHealth> ReadDriversAsync(TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var drivers = await DriversModule.ListDriversAsync(cancellationToken).ConfigureAwait(false);
        return Summarize(clock, drivers);
    }

    public static DriverHealth Summarize(TimeProvider clock, IReadOnlyList<InstalledDriver> drivers)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(drivers);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        return new DriverHealth(
            clock.GetUtcNow(),
            drivers.Count,
            drivers.Count(d => d.HasProblem),
            drivers.Count(d => DriverRules.Evaluate(d, null, today) == DriverStatus.Old),
            drivers.Where(d => d.HasProblem).Select(d => d.DeviceName).Order(StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    public static async Task<RegistryHealth> ReadRegistryAsync(TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var issues = await RegistryModule.AnalyzeAsync(null, cancellationToken).ConfigureAwait(false);
        return Summarize(clock.GetUtcNow(), issues);
    }

    public static RegistryHealth Summarize(DateTimeOffset now, IReadOnlyList<RegistryIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        return new RegistryHealth(
            now,
            issues.Count(i => i.Risk == RegistryRisk.SafeToRemove),
            issues.Count(i => i.Risk == RegistryRisk.ToCheck),
            issues.Count(i => i.InUserWritableFolder));
    }

    public static async Task<VulnerabilityHealth> ReadVulnerabilitiesAsync(TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var software = await CveModule.ListSoftwareAsync(cancellationToken).ConfigureAwait(false);
        var (database, matches) = await CveModule.AnalyzeAsync(software, cancellationToken).ConfigureAwait(false);
        return Summarize(clock.GetUtcNow(), database.UpdatedAt, matches, DismissedFlaws.Load(DismissedFlaws.DefaultPath));
    }

    /// <summary>Same rules as the Security tab: sure matches only, without the flaws the user dismissed.</summary>
    public static VulnerabilityHealth Summarize(
        DateTimeOffset now,
        DateTimeOffset? databaseDate,
        IReadOnlyList<SoftwareMatch> matches,
        DismissedFlaws dismissed)
    {
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(dismissed);
        var kept = matches
            .Select(m => m with { Cves = m.Cves.Where(c => !dismissed.IsDismissed(m.Software.Name, c.Id)).ToList() })
            .Where(m => m.Cves.Count > 0)
            .ToList();
        var sure = kept.Where(m => m.Confidence == MatchConfidence.High).ToList();
        var latest = sure
            .SelectMany(m => m.Cves.Select(c => (m.Software.Name, Cve: c)))
            .OrderByDescending(x => x.Cve.IsKnownExploited)
            .ThenByDescending(x => x.Cve.Score ?? 0)
            .ThenByDescending(x => x.Cve.Published)
            .Take(LatestFlaws)
            .Select(x => Flaw(x.Name, x.Cve))
            .ToList();
        var affected = sure
            .Select(m => (Match: m, Worst: m.Cves.OrderByDescending(c => c.IsKnownExploited).ThenByDescending(c => c.Score ?? 0).ThenByDescending(c => c.Published).First()))
            .OrderByDescending(x => x.Worst.IsKnownExploited)
            .ThenByDescending(x => x.Worst.Score ?? 0)
            .Select(x => new VulnerableProgram(x.Match.Software.Name, x.Match.Software.Version, x.Match.Cves.Count, Flaw(x.Match.Software.Name, x.Worst), x.Match.FixedVersion))
            .ToList();
        return new VulnerabilityHealth(
            now,
            databaseDate,
            sure.Count,
            sure.Count(m => m.IsKnownExploited),
            kept.Count(m => m.Confidence == MatchConfidence.Medium),
            latest,
            affected);
    }

    private static FlawItem Flaw(string program, CveSummary cve) => new(program, cve.Id, cve.Severity, cve.Summary, cve.IsKnownExploited);

    /// <summary>The 10 largest folders of the system drive (same scan as the Storage tab, about a minute).</summary>
    public static async Task<DiskHealth> ReadDiskAsync(TimeProvider clock, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var drives = DriveCatalog.GetDrives();
        var root = Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } r ? r : Path.GetPathRoot(Path.GetFullPath("."))!;
        var drive = DriveCatalog.Find(drives, root);
        var tree = await DiskScanner.ScanAsync(root, drive?.UsedBytes, progress, cancellationToken).ConfigureAwait(false);
        return new DiskHealth(
            clock.GetUtcNow(),
            root,
            drive?.UsedBytes ?? tree.Size,
            drive?.TotalBytes ?? 0,
            tree.Children.Where(c => c.IsDirectory).Take(10).Select(c => new FolderSize(c.FullPath, c.Size)).ToList());
    }
}
