using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Registry;

/// <summary>Registry security hygiene: orphan references and unusual startup hooks. Reading needs no admin rights.</summary>
public sealed class RegistryModule(TimeProvider clock) : IFeatureModule
{
    public string Id => "registry";

    public string Title => T("Registry");

    public string Description => T("Security hygiene · orphan references in startup, services, drivers, COM and shell extensions");

    public string IconGlyph => "\uE943";

    public int Order => 50;

    /// <summary>Every location read is readable by a standard user; only a fix goes through the elevated helper.</summary>
    public bool RequiresElevation => false;

    /// <summary>Reads the registry (a few seconds). Empty outside Windows.</summary>
    public static Task<IReadOnlyList<RegistryIssue>> AnalyzeAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<RegistryIssue>>(
            () =>
            {
                if (!OperatingSystem.IsWindows())
                {
                    return [];
                }

                var files = new FileProbe();
                var scanner = new RegistryScanner(new WindowsRegistryView(), files, new PathResolver(WindowsEnvironment.Read(), files));
                return HideUnremovable(scanner.Scan(progress, cancellationToken), RegistryBackups.ReadUnremovable());
            },
            cancellationToken);

    /// <summary>
    /// Client rule: entries the helper already failed to remove are not shown again. Unusual startup hooks stay
    /// visible: they are a security warning, not clean-up.
    /// </summary>
    public static IReadOnlyList<RegistryIssue> HideUnremovable(IReadOnlyList<RegistryIssue> issues, IReadOnlySet<string> unremovable)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(unremovable);
        return unremovable.Count == 0
            ? issues
            : issues.Where(i => i.Category == RegistryCategory.Persistence || !unremovable.Contains(i.FixId)).ToList();
    }

    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var issues = await AnalyzeAsync(progress, cancellationToken).ConfigureAwait(false);
        var findings = issues
            .Select(i => new ScanFinding(i.Name, i.Explanation, ToSeverity(i)))
            .ToList();
        return new ScanResult(Id, clock.GetUtcNow(), findings);
    }

    public static Severity ToSeverity(RegistryIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return issue.Category == RegistryCategory.Persistence || issue.InUserWritableFolder ? Severity.Medium : Severity.Low;
    }
}
