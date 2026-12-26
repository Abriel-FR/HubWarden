using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

public sealed record DriveSummary(string RootPath, string Label, string Format, long TotalBytes, long FreeBytes, bool IsFixed)
{
    public long UsedBytes => TotalBytes - FreeBytes;

    public double UsedShare => TotalBytes > 0 ? (double)UsedBytes / TotalBytes : 0;

    /// <summary>Used space from 0 to 100, for the gauge of the drive card.</summary>
    public double UsedPercent => Math.Clamp(UsedShare * 100, 0, 100);

    /// <summary>Gauge colour of the drive card: Good, Warning or Critical (see <see cref="FillKindFor"/>).</summary>
    public string FillKind => FillKindFor(UsedShare);

    /// <summary>e.g. "C:" or "D: Data".</summary>
    public string Name => $"{RootPath.TrimEnd('\\')} {Label}".Trim();

    /// <summary>e.g. "82 %".</summary>
    public string UsedPercentText => $"{Math.Floor(UsedPercent).ToString("0", System.Globalization.CultureInfo.CurrentCulture)} %";

    /// <summary>Right side of the drive card, e.g. "82 % full" or "Removable · 19 % full".</summary>
    public string StatusText => IsFixed ? T("{0} full", UsedPercentText) : T("Removable · {0} full", UsedPercentText);

    /// <summary>e.g. "356 GB / 476 GB".</summary>
    public string UsedText => $"{ByteSize.Format(UsedBytes)} / {ByteSize.Format(TotalBytes)}";

    /// <summary>e.g. "120 GB free of 476 GB".</summary>
    public string FreeText => T("{0} free of {1}", ByteSize.Format(FreeBytes), ByteSize.Format(TotalBytes));

    /// <summary>
    /// Fill thresholds agreed with the client: green below 75 %, yellow from 75 to 90 %,
    /// red above 90 % (Windows Explorer turns the bar red at the same point).
    /// </summary>
    public static string FillKindFor(double usedShare) => usedShare switch
    {
        > 0.90 => "Critical",
        >= 0.75 => "Warning",
        _ => "Good",
    };

    /// <summary>e.g. "C:\ System - 120 GB free of 476 GB".</summary>
    public string DisplayText =>
        T("{0} {1} - {2} free of {3}", RootPath, Label, ByteSize.Format(FreeBytes), ByteSize.Format(TotalBytes)).Replace("  ", " ", StringComparison.Ordinal);
}

public static class DriveCatalog
{
    /// <summary>Ready local drives (fixed and removable). Network and optical drives are left out.</summary>
    public static IReadOnlyList<DriveSummary> GetDrives()
    {
        var drives = new List<DriveSummary>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable))
                {
                    continue;
                }

                drives.Add(new DriveSummary(d.RootDirectory.FullName, d.VolumeLabel, d.DriveFormat, d.TotalSize, d.TotalFreeSpace, d.DriveType == DriveType.Fixed));
            }
            catch (IOException)
            {
                // Drive ejected or locked while listing: skip it.
            }
            catch (UnauthorizedAccessException)
            {
                // Drive the user may not read (e.g. BitLocker locked): skip it.
            }
        }

        return drives;
    }

    /// <summary>The drive that contains <paramref name="path"/>, if it is listed.</summary>
    public static DriveSummary? Find(IReadOnlyList<DriveSummary> drives, string path)
    {
        ArgumentNullException.ThrowIfNull(drives);
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return drives.FirstOrDefault(d => string.Equals(d.RootPath, root, StringComparison.OrdinalIgnoreCase));
    }
}
