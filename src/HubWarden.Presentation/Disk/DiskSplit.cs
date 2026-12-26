using System.Globalization;

namespace HubWarden.Presentation.Disk;

/// <summary>
/// Share of the Storage tab width given to the size tree (the treemap gets the rest), set with the splitter (D-12).
/// Kept in %LOCALAPPDATA%\HubWarden\disk-split.txt so the tab opens as the user left it.
/// A share rather than pixels, so it still fits after the window or the zoom changes.
/// </summary>
public static class DiskSplit
{
    public const double Min = 0.25;
    public const double Max = 0.80;
    public const double Default = 0.60;

    public static string DefaultPath => Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubWarden", "disk-split.txt");

    public static double Clamp(double share) => double.IsFinite(share) ? Math.Round(Math.Clamp(share, Min, Max), 3) : Default;

    /// <summary>New share after the splitter moved by <paramref name="delta"/> pixels in a <paramref name="total"/> pixel wide area.</summary>
    public static double Move(double share, double delta, double total) =>
        total > 0 ? Clamp(share + (delta / total)) : Clamp(share);

    /// <summary>Narrowest list and map, in pixels.</summary>
    public const double MinTree = 320;
    public const double MinMap = 220;

    /// <summary>
    /// Share to draw in a <paramref name="total"/> pixel wide area so neither side gets under its minimum width.
    /// In an area too small for both, the list wins two thirds.
    /// </summary>
    public static double Fit(double share, double total)
    {
        if (total <= 0)
        {
            return Clamp(share);
        }

        return total < MinTree + MinMap ? 2.0 / 3 : Math.Clamp(share, MinTree / total, 1 - (MinMap / total));
    }

    public static double Load(string path)
    {
        try
        {
            return File.Exists(path) && double.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var share)
                ? Clamp(share)
                : Default;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Default;
        }
    }

    public static void Save(string path, double share)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Clamp(share).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not saved: the tab simply opens with the default split next time.
        }
    }
}
