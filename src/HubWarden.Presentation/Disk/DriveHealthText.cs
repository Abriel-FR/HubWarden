using System.Globalization;
using HubWarden.Core.Health;
using HubWarden.Modules.Disk;
using static HubWarden.Core.Localization.L10n;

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
        DriveHealthState.Healthy => T("Healthy"),
        DriveHealthState.Watch => T("Worth watching"),
        DriveHealthState.Critical => T("Back up your files now"),
        _ => T("Health not reported"),
    };

    /// <summary>Short line on the drive card, with the one value that matters.</summary>
    public static string Line(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        var label = Label(health.State);
        return health switch
        {
            { State: DriveHealthState.Watch } when IsWorn(health) && !IsHot(health) => T("{0} · {1} % worn", label, health.Nvme!.WearPercent),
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
            (DriveBus.Sd or DriveBus.Mmc, _) => T("Memory card"),
            (DriveBus.Sata or DriveBus.Ata, true) => T("SATA SSD"),
            (DriveBus.Sata or DriveBus.Ata, false) => T("SATA hard drive"),
            (DriveBus.Sata or DriveBus.Ata, _) => "SATA",
            (_, true) => "SSD",
            (_, false) => T("Hard drive"),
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
                T("The drive no longer accepts changes. Copy your important files to another drive now, then replace it."),
            DriveHealthState.Critical =>
                health.Verdict == WindowsDriveVerdict.Unhealthy
                    ? T("Windows reports a serious problem. Copy your important files to another drive now, then plan to replace it.")
                    : T("The drive reports a serious problem. Copy your important files to another drive now, then plan to replace it."),
            DriveHealthState.Watch when IsHot(health) =>
                T("The drive says it is too hot. Check that the PC is not covered or full of dust."),
            DriveHealthState.Watch when IsWorn(health) =>
                T("The drive has used most of the writes its maker planned for. It can still work for a long time: keep a backup and think about a replacement."),
            DriveHealthState.Watch =>
                health.Verdict == WindowsDriveVerdict.Warning
                    ? T("Windows reports a warning. Nothing urgent: keep a recent backup.")
                    : T("The drive reports a warning. Nothing urgent: keep a recent backup."),
            DriveHealthState.Healthy =>
                health.Nvme is null ? T("Windows reports no problem with this drive.") : T("The drive reports no problem."),
            _ when health.Bus is DriveBus.Usb or DriveBus.Sd or DriveBus.Mmc =>
                T("USB drives and memory cards usually hide their health. This is normal, not a sign of a problem."),
            _ => T("This drive does not share its health with Windows."),
        };
    }

    public static string Note(DriveHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        return health.State switch
        {
            DriveHealthState.NotReported => T("Keep a backup of the files that matter to you."),
            DriveHealthState.Healthy when health.Nvme is null =>
                T("Temperature and wear are only available on NVMe drives. A healthy drive can still fail without warning: keep a backup."),
            DriveHealthState.Healthy => T("Read on this PC, no admin rights needed. A healthy drive can still fail without warning: keep a backup."),
            _ => T("Read on this PC, no admin rights needed."),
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
            new(T("Wear"), T("{0} % used", log.WearPercent), Math.Min(100, log.WearPercent), IsWorn(health) ? "Warning" : "Good"),
            new(T("Temperature"), log.TemperatureCelsius is { } celsius ? $"{celsius} °C" : T("Not reported")),
            new(T("Powered on"), $"{log.PowerOnHours.ToString("N0", culture)} h"),
            new(T("Data written"), ByteSize.Format((long)Math.Min(log.BytesWritten, 1e18))),
            new(T("Spare blocks left"), $"{log.SparePercent} %"),
            new(T("Data errors"), log.MediaErrors.ToString("N0", culture)),
        ];
    }

    private static bool IsWorn(DriveHealth health) => health.Nvme?.WearPercent >= DriveHealth.WornPercent;

    private static bool IsHot(DriveHealth health) => health.Nvme?.Warnings.HasFlag(NvmeWarnings.Temperature) == true;
}
