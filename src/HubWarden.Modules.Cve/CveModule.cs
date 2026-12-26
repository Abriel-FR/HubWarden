using HubWarden.Core.Modules;
using HubWarden.Core.Network;
using HubWarden.Modules.Cve.Data;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Cve;

/// <summary>Match installed software against published CVEs, entirely on this PC.</summary>
public sealed class CveModule(TimeProvider clock) : IFeatureModule
{
    public string Id => "cve";

    public string Title => T("Vulnerabilities");

    public string Description => T("Match installed software against published CVEs.");

    public string IconGlyph => "";

    public int Order => 40;

    public bool RequiresElevation => false;

    /// <summary>Programs installed on this PC (registry only, no network). Empty outside Windows.</summary>
    public static Task<IReadOnlyList<InstalledSoftware>> ListSoftwareAsync(CancellationToken cancellationToken) =>
        Task.Run(() => ReadSoftware(cancellationToken), cancellationToken);

    private static IReadOnlyList<InstalledSoftware> ReadSoftware(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        return SoftwareInventory.Build(SoftwareRegistryReader.ReadAll(cancellationToken));
    }

    // One client for the app's life. Generic user agent: no version, no identifier.
    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var client = new HttpClient(NetworkPolicy.CreateHandler()) { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HubWarden");
        return client;
    });

    /// <summary>
    /// Updates the local vulnerability database from the public NVD and CISA feeds (whole files only,
    /// nothing about this PC is sent). Offline, the previous database stays usable.
    /// </summary>
    public Task<SyncResult> UpdateDatabaseAsync(IProgress<(double Percent, string Status)>? progress, CancellationToken cancellationToken) =>
        Task.Run(
            async () =>
            {
                using var store = new VulnerabilityStore(VulnerabilityStore.DefaultPath);
                return await new FeedSync(Http.Value, store, clock).UpdateAsync(progress, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// Compares the programs with the local database. No network: works offline with the last download.
    /// Returns the database state and the programs with known flaws, most urgent first.
    /// </summary>
    public static Task<(SyncResult Database, IReadOnlyList<SoftwareMatch> Matches)> AnalyzeAsync(
        IReadOnlyList<InstalledSoftware> software,
        CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                if (!File.Exists(VulnerabilityStore.DefaultPath))
                {
                    IReadOnlyList<SoftwareMatch> none = [];
                    return (new SyncResult(false, 0, 0, null, null), none);
                }

                using var store = new VulnerabilityStore(VulnerabilityStore.DefaultPath);
                var info = new SyncResult(false, store.CveCount, store.KnownExploitedCount, store.LastUpdate, null);
                cancellationToken.ThrowIfCancellationRequested();
                return (info, VulnerabilityMatcher.Match(software, store.FindByProduct));
            },
            cancellationToken);

    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new ScanProgress(0, T("Reading installed software...")));
        var software = await ListSoftwareAsync(cancellationToken).ConfigureAwait(false);
        var (_, matches) = await AnalyzeAsync(software, cancellationToken).ConfigureAwait(false);
        var findings = matches
            .Select(m => new ScanFinding(
                m.Software.Name,
                m.Cves.Count == 1 ? "1 known flaw" : $"{m.Cves.Count} known flaws",
                m.IsKnownExploited ? Severity.Critical : m.MaxScore >= 7 ? Severity.High : Severity.Medium))
            .ToList();
        progress?.Report(new ScanProgress(100, $"{software.Count} programs checked."));
        return new ScanResult(Id, clock.GetUtcNow(), findings);
    }
}
