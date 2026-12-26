using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Drivers;

/// <summary>Check installed drivers and update them from official sources (Windows Update only).</summary>
public sealed class DriversModule(TimeProvider clock) : IFeatureModule
{
    public string Id => "drivers";

    public string Title => T("Drivers");

    public string Description => T("Check installed drivers and update them from official sources.");

    public string IconGlyph => "";

    public int Order => 30;

    /// <summary>Reading drivers needs no admin rights; only installing an update goes through the elevated helper.</summary>
    public bool RequiresElevation => false;

    /// <summary>Reads every present device and its driver (a few hundred ms). Empty outside Windows.</summary>
    public static Task<IReadOnlyList<InstalledDriver>> ListDriversAsync(CancellationToken cancellationToken) =>
        Task.Run(() => ReadDrivers(cancellationToken), cancellationToken);

    /// <summary>
    /// Driver updates offered by Windows Update. The query is made by Windows itself (as in Settings),
    /// HubWarden adds nothing to it. Empty outside Windows.
    /// </summary>
    public static Task<IReadOnlyList<DriverOffer>> SearchUpdatesAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult<IReadOnlyList<DriverOffer>>([]);
        }

        // The WUA search itself cannot be interrupted; cancelling stops waiting for it.
        return WindowsUpdateClient.SearchDriversAsync().WaitAsync(cancellationToken);
    }

    public static string DescribeUpdateError(Exception error)
    {
        if (!OperatingSystem.IsWindows())
        {
            return error?.Message ?? string.Empty;
        }

        return WindowsUpdateClient.Describe(error);
    }

    private static IReadOnlyList<InstalledDriver> ReadDrivers(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        return DeviceInventory.ReadAll(cancellationToken);
    }

    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new ScanProgress(0, T("Reading installed drivers...")));
        var drivers = await ListDriversAsync(cancellationToken).ConfigureAwait(false);
        var findings = drivers
            .Where(d => d.HasProblem)
            .Select(d => new ScanFinding(d.DeviceName, DriverText.Problem(d.ProblemCode), Severity.Medium))
            .ToList();
        progress?.Report(new ScanProgress(100, $"{drivers.Count} drivers read."));
        return new ScanResult(Id, clock.GetUtcNow(), findings);
    }
}
