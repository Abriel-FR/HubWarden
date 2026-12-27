using System.Globalization;

namespace HubWarden.Modules.Cve;

/// <summary>Turns raw "Uninstall" registry entries into the list shown to the user (same rules as Settings > Apps).</summary>
public static class SoftwareInventory
{
    private static readonly string[] HiddenReleaseTypes = ["Update", "Hotfix", "Security Update", "Service Pack"];

    public static IReadOnlyList<InstalledSoftware> Build(IEnumerable<UninstallEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        // The same program is often registered twice (32- and 64-bit views, machine and user): keep one line.
        var merged = new Dictionary<(string, string), InstalledSoftware>();
        foreach (var entry in entries)
        {
            if (!IsVisible(entry))
            {
                continue;
            }

            var software = new InstalledSoftware(
                entry.DisplayName!.Trim(),
                entry.Publisher?.Trim() ?? string.Empty,
                entry.DisplayVersion?.Trim() ?? string.Empty,
                ParseDate(entry.InstallDate),
                entry.Scope,
                PublisherSite.FirstUsable(entry.UpdateUrl, entry.AboutUrl, entry.HelpUrl));
            var key = (software.Name.ToUpperInvariant(), software.Version);
            if (!merged.TryGetValue(key, out var existing))
            {
                merged[key] = software;
                continue;
            }

            var kept = IsBetter(software, existing) ? software : existing;
            merged[key] = kept with { Website = kept.Website ?? software.Website ?? existing.Website };
        }

        return [.. merged.Values.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Version, StringComparer.Ordinal)];
    }

    private static bool IsVisible(UninstallEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.DisplayName)
        && !entry.SystemComponent
        && string.IsNullOrEmpty(entry.ParentKeyName)
        && !HiddenReleaseTypes.Contains(entry.ReleaseType ?? string.Empty, StringComparer.OrdinalIgnoreCase);

    // Prefer the entry that says more (publisher, date).
    private static bool IsBetter(InstalledSoftware candidate, InstalledSoftware existing) =>
        (existing.Publisher.Length == 0 && candidate.Publisher.Length > 0)
        || (existing.InstallDate is null && candidate.InstallDate is not null);

    /// <summary>Uninstall entries store the date as yyyyMMdd; anything else is ignored.</summary>
    public static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value?.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}
