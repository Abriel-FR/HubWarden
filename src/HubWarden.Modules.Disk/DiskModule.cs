using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

/// <summary>See which folders take up the most space on your drives (WizTree-like).</summary>
public sealed class DiskModule(TimeProvider clock) : IFeatureModule
{
    public string Id => "disk";

    public string Title => T("Disk usage");

    public string Description => T("See which folders take up the most space on your drives.");

    public string IconGlyph => "\uEDA2";

    public int Order => 20;

    public bool RequiresElevation => false;

    /// <summary>Generic scan (used by the dashboard later): the 10 largest top-level folders of the system drive.</summary>
    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var drives = DriveCatalog.GetDrives();
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } r ? r : Path.GetPathRoot(Path.GetFullPath("."))!;
        var drive = DriveCatalog.Find(drives, systemRoot);
        var root = await DiskScanner.ScanAsync(systemRoot, drive?.UsedBytes, progress, cancellationToken).ConfigureAwait(false);
        var findings = root.Children
            .Where(c => c.IsDirectory)
            .Take(10)
            .Select(c => new ScanFinding(c.FullPath, T("{0} - {1:N0} files", ByteSize.Format(c.Size), c.FileCount), Severity.Info))
            .ToList();
        return new ScanResult(Id, clock.GetUtcNow(), findings);
    }
}
