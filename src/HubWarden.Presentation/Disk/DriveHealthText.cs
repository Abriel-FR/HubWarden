using System.Globalization;
using HubWarden.Core.Health;
using HubWarden.Modules.Disk;

namespace HubWarden.Presentation.Disk;

/// <summary>One value of the health details, e.g. "Temperature" / "41 °C", with a small gauge (0 to 100) when <paramref name="GaugeKind"/> is set.</summary>
public sealed record DriveFact(string Label, string Value, double Gauge = 0, string GaugeKind = "");

/// <summary>
/// Words for the health of a drive. Agreed with the client: precise and calm, "back up now" only when the drive
/// or Windows itself reports a serious problem.
/// </summary>
public static class DriveHealthText
{
    public static string Kind(DriveHealthState state) => state switch
    {
        DriveHealthState.Healthy => "Good",
        DriveHealthState.Watch => "Warning",
        DriveHealthState.Critical => "Critical",
        _ => "Neutral",
    };

    public static string Label(DriveHealthState state) => state switch
    {
        DriveHealthState.Healthy => "Healthy",
        DriveHealthState.Watch => "Worth watching",
        DriveHealthState.Critical => "Back up your files now",
        _ => "Health not reported",
    };

    /// <summary>Short line on the drive card, with the one value that matters.</summary>
    public static string Line(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        var label = Label(health.State);
        return health switch
        {
            { State: DriveHealthState.Watch } when IsWorn(health) && !IsHot(health) => $"{label} · {health.Nvme!.WearPercent} % worn",
            { State: DriveHealthState.Healthy or DriveHealthState.Watch, Nvme.TemperatureCelsius: { } celsius } => $"{label} · {celsius} °C",
            _ => label,
        };
    }

    /// <summary>e.g. "Samsung SSD 980 1TB · NVMe SSD".</summary>
    public static string DriveName(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        var type = (health.Bus, health.IsSolidState) switch
        {
            (DriveBus.Nvme, _) => "NVMe SSD",
            (DriveBus.Usb, _) => "USB",
            (DriveBus.Sd or DriveBus.Mmc, _) => "Memory card",
            (DriveBus.Sata or DriveBus.Ata, true) => "SATA SSD",
            (DriveBus.Sata or DriveBus.Ata, false) => "SATA hard drive",
            (DriveBus.Sata or DriveBus.Ata, _) => "SATA",
            (_, true) => "SSD",
            (_, false) => "Hard drive",
            _ => string.Empty,
        };
        return string.Join(" · ", new[] { health.Model, type }.Where(s => s.Length > 0));
    }

    public static string Advice(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        return health.State switch
        {
            DriveHealthState.Critical when health.Nvme?.Warnings.HasFlag(NvmeWarnings.ReadOnly) == true =>
                "The drive no longer accepts changes. Copy your important files to another drive now, then replace it.",
            DriveHealthState.Critical =>
                $"{Source(health)} a serious problem. Copy your important files to another drive now, then plan to replace it.",
            DriveHealthState.Watch when IsHot(health) =>
                "The drive says it is too hot. Check that the PC is not covered or full of dust.",
            DriveHealthState.Watch when IsWorn(health) =>
                "The drive has used most of the writes its maker planned for. It can still work for a long time: keep a backup and think about a replacement.",
            DriveHealthState.Watch =>
                $"{(health.Verdict == WindowsDriveVerdict.Warning ? "Windows" : "The drive")} reports a warning. Nothing urgent: keep a recent backup.",
            DriveHealthState.Healthy =>
                health.Nvme is null ? "Windows reports no problem with this drive." : "The drive reports no problem.",
            _ when health.Bus is DriveBus.Usb or DriveBus.Sd or DriveBus.Mmc =>
                "USB drives and memory cards usually hide their health. This is normal, not a sign of a problem.",
            _ => "This drive does not share its health with Windows.",
        };
    }

    public static string Note(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        return health.State switch
        {
            DriveHealthState.NotReported => "Keep a backup of the files that matter to you.",
            DriveHealthState.Healthy when health.Nvme is null =>
                "Temperature and wear are only available on NVMe drives. A healthy drive can still fail without warning: keep a backup.",
            DriveHealthState.Healthy => "Read on this PC, no admin rights needed. A healthy drive can still fail without warning: keep a backup.",
            _ => "Read on this PC, no admin rights needed.",
        };
    }

    /// <summary>Values of the health log; empty when the drive gives none.</summary>
    public static IReadOnlyList<DriveFact> Facts(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        if (health.Nvme is not { } log)
        {
            return [];
        }

        var culture = CultureInfo.CurrentCulture;
        return
        [
            new("Wear", $"{log.WearPercent} % used", Math.Min(100, log.WearPercent), IsWorn(health) ? "Warning" : "Good"),
            new("Temperature", log.TemperatureCelsius is { } celsius ? $"{celsius} °C" : "Not reported"),
            new("Powered on", $"{log.PowerOnHours.ToString("N0", culture)} h"),
            new("Data written", ByteSize.Format((long)Math.Min(log.BytesWritten, 1e18))),
            new("Spare blocks left", $"{log.SparePercent} %"),
            new("Data errors", log.MediaErrors.ToString("N0", culture)),
        ];
    }

    private static string Source(DriveHealth health) =>
        health.Verdict == WindowsDriveVerdict.Unhealthy ? "Windows reports" : "The drive reports";

    private static bool IsWorn(DriveHealth health) => health.Nvme?.WearPercent >= DriveHealth.WornPercent;

    private static bool IsHot(DriveHealth health) => health.Nvme?.Warnings.HasFlag(NvmeWarnings.Temperature) == true;
}
