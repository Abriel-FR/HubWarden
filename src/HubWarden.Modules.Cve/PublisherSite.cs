namespace HubWarden.Modules.Cve;

/// <summary>
/// The publisher's website of a program, without any online search: the official page of a well-known program
/// (compiled into the app), else the address the program's own installer declared to Windows.
/// Nothing is opened or downloaded unless the user clicks the link.
/// </summary>
public static class PublisherSite
{
    public static Uri? Of(InstalledSoftware software)
    {
        ArgumentNullException.ThrowIfNull(software);
        return VulnerabilityMatcher.OfficialSite(software.Name) ?? software.Website;
    }

    /// <summary>First usable address among those declared by the installer, best first.</summary>
    public static Uri? FirstUsable(params string?[] declared)
    {
        ArgumentNullException.ThrowIfNull(declared);
        return declared.Select(Clean).FirstOrDefault(u => u is not null);
    }

    /// <summary>
    /// Any program can write these registry values, so only a plain public web address is kept: always https,
    /// no user name, port, IP address or local name. The query and fragment, which could carry an identifier, are removed.
    /// </summary>
    public static Uri? Clean(string? declared)
    {
        var text = declared?.Trim() ?? string.Empty;
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0
            || uri.HostNameType != UriHostNameType.Dns
            || !uri.IdnHost.Contains('.', StringComparison.Ordinal)
            || uri.IdnHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new Uri($"https://{uri.IdnHost}{uri.AbsolutePath}");
    }

    /// <summary>Host shown to the user before the click ("python.org"), in ASCII so a look-alike name is visible.</summary>
    public static string DisplayHost(Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return site.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? site.IdnHost[4..] : site.IdnHost;
    }
}
