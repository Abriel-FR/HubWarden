namespace HubWarden.Presentation.Disk;

/// <summary>Shortens a path for a one-line display: the drive and the end of the path stay, e.g. "J:\...\bundle\153a87".</summary>
public static class PathShortener
{
    /// <summary>
    /// The longest form accepted by <paramref name="fits"/>, dropping folders after the drive one at a time.
    /// When even the shortest form does not fit, it is returned anyway (the view trims it).
    /// </summary>
    public static string Shorten(string path, Func<string, bool> fits)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(fits);
        if (fits(path))
        {
            return path;
        }

        // "\\server\share\..." keeps its two leading backslashes.
        var start = path.StartsWith(@"\\", StringComparison.Ordinal) ? 2 : 0;
        var rootEnd = path.IndexOf('\\', start);
        if (rootEnd < 0)
        {
            return path;
        }

        var root = path[..(rootEnd + 1)];
        var shortest = path;
        for (var next = path.IndexOf('\\', rootEnd + 1); next >= 0 && next < path.Length - 1; next = path.IndexOf('\\', next + 1))
        {
            shortest = $"{root}...{path[next..]}";
            if (fits(shortest))
            {
                break;
            }
        }

        return shortest;
    }
}
