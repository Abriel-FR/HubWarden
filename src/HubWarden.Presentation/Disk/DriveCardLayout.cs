namespace HubWarden.Presentation.Disk;

/// <summary>Width of the drive cards at the top of the Storage tab: equal cards sharing the row, as in the mockup.</summary>
public static class DriveCardLayout
{
    public const double Gap = 16;
    public const double MinWidth = 250;
    public const double MaxWidth = 520;

    /// <summary>
    /// Width of one card (gap excluded) for <paramref name="count"/> drives in a row of <paramref name="available"/> pixels.
    /// Cards never get narrower than <see cref="MinWidth"/>: the extra ones go to a second row.
    /// </summary>
    public static double CardWidth(double available, int count)
    {
        if (available <= 0 || count <= 0)
        {
            return MinWidth;
        }

        var fit = Math.Max(1, (int)((available + Gap) / (MinWidth + Gap)));
        var perRow = Math.Min(fit, count);

        // Rounded down so rounding never pushes the last card to the next row.
        var width = Math.Floor((available + Gap) / perRow) - Gap;
        return Math.Clamp(width, Math.Min(MinWidth, width), MaxWidth);
    }
}
