using System.Globalization;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk;

public static class ByteSize
{
    private static string Unit(int power) => power switch
    {
        0 => T("B"),
        1 => T("KB"),
        2 => T("MB"),
        3 => T("GB"),
        4 => T("TB"),
        _ => T("PB"),
    };

    /// <summary>Human readable size with automatic unit (1024 based), e.g. "12.4 GB".</summary>
    public static string Format(long bytes)
    {
        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Max(bytes, 0)} {Unit(0)}");
        }

        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < 5)
        {
            value /= 1024;
            unit++;
        }

        var format = value >= 100 ? "0" : "0.0";
        return value.ToString(format, Numbers) + " " + Unit(unit);
    }
}
