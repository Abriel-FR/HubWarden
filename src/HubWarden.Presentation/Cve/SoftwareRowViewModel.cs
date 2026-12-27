using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Cve;

/// <summary>One installed program in the "Vulnerabilities" list, with its known flaws if any.</summary>
public sealed class SoftwareRowViewModel(InstalledSoftware software, SoftwareMatch? match = null, int dismissedCount = 0, bool isChecked = true) : ObservableObject
{
    /// <summary>Flaws the user marked "Not relevant for me" (C-07); not in <see cref="Match"/>.</summary>
    public int DismissedCount { get; } = dismissedCount;

    /// <summary>False until the flaw lists are downloaded: the program is then neither safe nor at risk.</summary>
    public bool IsChecked { get; } = isChecked;

    public bool HasDismissed => DismissedCount > 0;

    public string DismissedText => DismissedCount == 1
        ? T("You marked 1 flaw as not relevant for this program.")
        : T("You marked {0} flaws as not relevant for this program.", DismissedCount);

    public InstalledSoftware Software { get; } = software ?? throw new ArgumentNullException(nameof(software));

    public SoftwareMatch? Match { get; } = match;

    public string Name => Software.Name;

    public string Publisher => Software.Publisher.Length > 0 ? Software.Publisher : T("Unknown publisher");

    public string Version => Software.Version.Length > 0 ? Software.Version : T("Unknown version");

    public string InstalledOn => Software.InstallDate?.ToString("d", CultureInfo.CurrentCulture) ?? T("Unknown");

    public string ScopeText => Software.Scope == InstallScope.Machine ? T("All users") : T("Current user only");

    /// <summary>Second line of the row: publisher · version · install date.</summary>
    public string Meta => string.Join(
        " · ",
        new[] { Software.Publisher, Software.Version, Software.InstallDate?.ToString("d", CultureInfo.CurrentCulture) }
            .Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>Any match, sure or to check: the detail panel and winget apply.</summary>
    public bool IsVulnerable => Match is not null;

    /// <summary>Well-known program (High confidence): counted as a flaw.</summary>
    public bool IsConfirmed => Match is { Confidence: MatchConfidence.High };

    /// <summary>Name-based guess (Medium confidence): shown as "to check", never counted as a flaw.</summary>
    public bool NeedsCheck => Match is { Confidence: MatchConfidence.Medium };

    /// <summary>Only sure matches raise the "actively exploited" alarm.</summary>
    public bool IsKnownExploited => IsConfirmed && Match!.IsKnownExploited;

    public int CveCount => Match?.Cves.Count ?? 0;

    public string StatusText => Match switch
    {
        null when DismissedCount > 0 => T("Dismissed by you"),
        null when !IsChecked => T("Not checked yet"),
        null => T("No known flaw"),
        { Confidence: MatchConfidence.Medium } => N(CveCount, "To check: {0} possible flaw", "To check: {0} possible flaws"),
        { IsKnownExploited: true } => T("Actively exploited"),
        _ => N(CveCount, "{0} known flaw", "{0} known flaws"),
    };

    /// <summary>Colour family of the status pill (docs/design.md).</summary>
    public string StatusKind => Match switch
    {
        null when DismissedCount > 0 => "Neutral",
        null when !IsChecked => "Neutral",
        null => "Good",
        { Confidence: MatchConfidence.Medium } => "Neutral",
        { IsKnownExploited: true } => "Critical",
        _ => "Warning",
    };

    public string ConfidenceText => Match?.Confidence switch
    {
        MatchConfidence.High => T("High: well-known program, exact product name."),
        MatchConfidence.Medium => T("To check: the name and publisher look like the product in these flaws, but HubWarden cannot be sure it is the same program. Compare your version with each flaw below before acting."),
        _ => string.Empty,
    };

    /// <summary>winget cannot update an old copy that its publisher replaced: the advice is to uninstall it.</summary>
    public bool CanUpdate => IsVulnerable && !Software.IsOutdatedCopy;

    public bool ShouldUninstall => IsVulnerable && Software.IsOutdatedCopy;

    /// <summary>Publisher's website, opened only when the user clicks it. Null when none is known.</summary>
    public Uri? PublisherUrl { get; } = PublisherSite.Of(software);

    public bool HasPublisherUrl => PublisherUrl is not null;

    /// <summary>Shows where the link goes before the click.</summary>
    public string PublisherLinkText => PublisherUrl is { } url ? T("Publisher's website ({0})", PublisherSite.DisplayHost(url)) : string.Empty;

    /// <summary>Recommended action (C-04).</summary>
    public string FixText => Software.IsOutdatedCopy
        ? T("Old copy, replaced by a newer app. If you no longer use it, uninstall it.")
        : Match?.FixedVersion is { } fixedIn
        ? T("Update to version {0} or later.", fixedIn)
        : T("Update to the latest version. If none fixes these flaws yet, check the publisher's advice.");

    public IReadOnlyList<CveItemViewModel> Cves { get; } = match?.Cves.Select(c => new CveItemViewModel(c, match.RangeOf(c.Id), software.Version)).ToList() ?? [];

    public bool Matches(string search) =>
        Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || Software.Publisher.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || Cves.Any(c => c.Id.Contains(search, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One CVE in the detail panel.</summary>
public sealed class CveItemViewModel(CveSummary cve, AffectedRange? range = null, string installedVersion = "")
{
    public CveSummary Cve { get; } = cve ?? throw new ArgumentNullException(nameof(cve));

    /// <summary>Why it matched: "Affects versions before 1.145.3 · yours: 1.143.0".</summary>
    public string WhyText => range is null
        ? string.Empty
        : T("Affects {0} · yours: {1}", VulnerabilityMatcher.Describe(range), (installedVersion.Length > 0 ? installedVersion : T("unknown")));

    public bool HasWhy => WhyText.Length > 0;

    public string Id => Cve.Id;

    public string ScoreText => Cve.Score is { } score
        ? T("{0:0.0} {1}", score, SeverityText.Of(Cve.Severity))
        : T("Not scored yet");

    public string Summary => Cve.Summary;

    public string PublishedText => T("Published {0:d}", Cve.Published);

    public bool IsKnownExploited => Cve.IsKnownExploited;

    public string ExploitedText => Cve.IsRansomware ? T("Actively exploited, used by ransomware") : T("Actively exploited");

    /// <summary>Public NVD page, opened only when the user clicks it.</summary>
    public Uri Url => new($"https://nvd.nist.gov/vuln/detail/{Uri.EscapeDataString(Cve.Id)}");
}
