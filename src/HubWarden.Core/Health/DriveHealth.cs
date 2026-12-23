namespace HubWarden.Core.Health;

/// <summary>Ordered from the least to the most serious.</summary>
public enum DriveHealthState
{
    NotReported,
    Healthy,
    Watch,
    Critical,
}

/// <summary>Same values as BusType in the Windows Storage API (only the ones the app needs).</summary>
public enum DriveBus
{
    Unknown = 0,
    Ata = 3,
    Usb = 7,
    Raid = 8,
    Sata = 11,
    Sd = 12,
    Mmc = 13,
    Nvme = 17,
}

/// <summary>Same values as HealthStatus of MSFT_PhysicalDisk.</summary>
public enum WindowsDriveVerdict
{
    Healthy = 0,
    Warning = 1,
    Unhealthy = 2,
    Unknown = 5,
}

/// <summary>Health of the physical drive behind a volume. Read locally without admin rights, never sent anywhere.</summary>
public sealed record DriveHealth(
    string Model,
    DriveBus Bus,
    bool? IsSolidState,
    WindowsDriveVerdict Verdict,
    NvmeHealthLog? Nvme)
{
    /// <summary>From this wear on, the drive is past most of the writes its maker planned for.</summary>
    public const int WornPercent = 90;

    public static readonly DriveHealth NotReported = new(string.Empty, DriveBus.Unknown, null, WindowsDriveVerdict.Unknown, null);

    /// <summary>
    /// Alerts only on what the drive or Windows itself reports, never on a guess.
    /// USB enclosures and memory cards hide the drive: "healthy" from Windows means nothing there, so it is not shown.
    /// </summary>
    public DriveHealthState State
    {
        get
        {
            const NvmeWarnings Serious = NvmeWarnings.SpareLow | NvmeWarnings.ReliabilityDegraded | NvmeWarnings.ReadOnly;
            var warnings = Nvme?.Warnings ?? NvmeWarnings.None;
            if (Verdict == WindowsDriveVerdict.Unhealthy || (warnings & Serious) != 0)
            {
                return DriveHealthState.Critical;
            }

            if (Verdict == WindowsDriveVerdict.Warning || warnings != NvmeWarnings.None || Nvme?.WearPercent >= WornPercent)
            {
                return DriveHealthState.Watch;
            }

            return Nvme is not null || (Verdict == WindowsDriveVerdict.Healthy && !HidesDrive)
                ? DriveHealthState.Healthy
                : DriveHealthState.NotReported;
        }
    }

    private bool HidesDrive => Bus is DriveBus.Usb or DriveBus.Sd or DriveBus.Mmc or DriveBus.Unknown;

    /// <summary>A volume can span several drives: the most serious one counts.</summary>
    public static DriveHealth Worst(IEnumerable<DriveHealth> drives) => drives.MaxBy(d => d.State) ?? NotReported;
}

/// <summary>Reads the health of the drive behind a volume. Implemented in HubWarden.Platform.</summary>
public interface IDriveHealthReader
{
    /// <summary>Health by volume root ("C:\"), for the given roots. A drive that does not answer is "not reported".</summary>
    IReadOnlyDictionary<string, DriveHealth> Read(IReadOnlyList<string> roots);
}
