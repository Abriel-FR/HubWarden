using HubWarden.Core.Health;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Home;

/// <summary>One thing that lowers the score, with the tab that fixes it.</summary>
public sealed record HealthAction(string TabId, string Text, int Points)
{
    public string PointsText => $"+{Points}";

    public string PointsTip => T("+{0} points if fixed", Points);
}

/// <summary>Score out of 100, the actions behind it and a state per tab.</summary>
public sealed record HealthResult(int Score, IReadOnlyList<HealthAction> Actions, IReadOnlyDictionary<string, string> TabKinds, IReadOnlyList<string> Stale)
{
    /// <summary>docs/design.md score rings: 0-69 critical, 70-84 warning, 85-100 good.</summary>
    public string Kind => Score >= 85 ? "Good" : Score >= 70 ? "Warning" : "Critical";

    public string Label => Score >= 85 ? T("Good shape") : Score >= 70 ? T("Needs attention") : T("At risk");

    /// <summary>
    /// Score of one area for its card ring: 100 minus twice the points it costs, or null when the area has
    /// no recent result. Twice, because each area is capped well below 100 in the overall score.
    /// </summary>
    public int? AreaScore(string tab) =>
        TabKinds.TryGetValue(tab, out var kind) && kind != "Neutral"
            ? Math.Max(0, 100 - (2 * Actions.Where(a => a.TabId == tab).Sum(a => a.Points)))
            : null;
}

/// <summary>
/// Local health score. Rules agreed with the client: only sure findings count ("To check" never lowers the score),
/// each area has a cap so one problem cannot hide everything else, and a result older than 14 days is shown
/// as "to refresh" instead of counting.
/// </summary>
public static class HealthScore
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(14);

    public static HealthResult Compute(HealthSnapshot snapshot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var actions = new List<HealthAction>();
        var stale = new List<string>();
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);

        bool Fresh(string tab, DateTimeOffset? checkedAt)
        {
            if (checkedAt is null)
            {
                kinds[tab] = "Neutral";
                return false;
            }

            if (now - checkedAt.Value > StaleAfter)
            {
                stale.Add(tab);
                kinds[tab] = "Neutral";
                return false;
            }

            kinds[tab] = "Good";
            return true;
        }

        if (snapshot.Vulnerabilities is { DatabaseDate: not null } cve && Fresh("cve", cve.CheckedAt))
        {
            var exploited = Math.Min(30, cve.Exploited * 15);
            var other = Math.Min(20, (cve.Programs - cve.Exploited) * 5);
            Add(actions, "cve", cve.Exploited == 1 ? T("Update the program with an actively exploited flaw") : T("Update the {0} programs with actively exploited flaws", cve.Exploited), exploited);
            Add(actions, "cve", N(cve.Programs - cve.Exploited, "Update {0} program with known flaws", "Update {0} programs with known flaws"), other);
            kinds["cve"] = cve.Exploited > 0 ? "Critical" : cve.Programs > 0 ? "Warning" : "Good";
        }
        else if (snapshot.Vulnerabilities is { DatabaseDate: null })
        {
            kinds["cve"] = "Neutral";
        }
        else
        {
            Fresh("cve", null);
        }

        if (snapshot.Drivers is { } drivers && Fresh("drivers", drivers.CheckedAt))
        {
            Add(actions, "drivers", N(drivers.Problems, "Fix {0} device with a driver problem", "Fix {0} devices with a driver problem"), Math.Min(10, drivers.Problems * 5));
            kinds["drivers"] = drivers.Problems > 0 ? "Critical" : "Good";
        }
        else if (snapshot.Drivers is null)
        {
            Fresh("drivers", null);
        }

        if (snapshot.Registry is { } registry && Fresh("registry", registry.CheckedAt))
        {
            Add(actions, "registry", N(registry.Hijackable, "Remove {0} entry that malware could use", "Remove {0} entries that malware could use"), Math.Min(10, registry.Hijackable * 5));
            var leftovers = registry.Safe - registry.Hijackable;
            Add(actions, "registry", T("Clean {0} registry leftovers", leftovers), Math.Min(5, (leftovers + 9) / 10));
            kinds["registry"] = registry.Hijackable > 0 ? "Critical" : "Good";
        }
        else if (snapshot.Registry is null)
        {
            Fresh("registry", null);
        }

        if (snapshot.Disk is { } disk && Fresh("disk", disk.CheckedAt))
        {
            var points = disk.UsedRatio >= 0.95 ? 10 : disk.UsedRatio >= 0.9 ? 5 : 0;
            Add(actions, "disk", T("Free up space on {0} ({1:P0} full)", disk.Root.TrimEnd('\\'), disk.UsedRatio), points);
            kinds["disk"] = points >= 10 ? "Critical" : points > 0 ? "Warning" : "Good";
        }
        else if (snapshot.Disk is null)
        {
            Fresh("disk", null);
        }

        if (snapshot.Drives is { } drives && now - drives.CheckedAt <= StaleAfter)
        {
            // Partitions of one drive share its state: name them together and count them once.
            var worst = drives.Worst;
            var names = string.Join(", ", drives.Drives.Where(d => d.State == worst).Select(d => d.Root.TrimEnd('\\')));
            if (worst == DriveHealthState.Critical)
            {
                Add(actions, "disk", T("Back up your files on {0} now: the drive has a serious problem", names), 25);
                kinds["disk"] = "Critical";
            }
            else if (worst == DriveHealthState.Watch)
            {
                Add(actions, "disk", T("Keep an eye on the health of {0}", names), 5);
                kinds["disk"] = kinds["disk"] == "Critical" ? "Critical" : "Warning";
            }
        }

        if (snapshot.Security is { } security && Fresh("security", security.CheckedAt))
        {
            foreach (var check in security.Checks)
            {
                var full = check.Id switch
                {
                    SecurityRules.AntivirusId => 20,
                    SecurityRules.FirewallId or SecurityRules.UacId or SecurityRules.RemoteDesktopId or SecurityRules.Smb1Id => 10,
                    SecurityRules.EncryptionId => 6,
                    SecurityRules.UpdatesId => 5,
                    SecurityRules.SecureBootId or SecurityRules.TpmId or SecurityRules.MemoryIntegrityId => 4,
                    _ => 0,
                };
                var points = check.State switch
                {
                    SecurityState.Off => full,
                    SecurityState.Warning => full / 2,
                    _ => 0,
                };
                Add(actions, "security", ActionFor(check), points);
            }

            kinds["security"] = security.Checks.Any(c => c.State == SecurityState.Off) ? "Critical"
                : security.Checks.Any(c => c.State == SecurityState.Warning) ? "Warning" : "Good";
        }

        var ordered = actions.OrderByDescending(a => a.Points).ToList();
        return new HealthResult(Math.Max(0, 100 - ordered.Sum(a => a.Points)), ordered, kinds, stale);
    }

    private static string ActionFor(SecurityCheck check) => check switch
    {
        { Id: SecurityRules.RemoteDesktopId } => T("Close Remote Desktop if you do not use it"),
        { Id: SecurityRules.Smb1Id } => T("Remove the old SMBv1 file sharing"),
        { OldCertificates: true } => T("Renew the certificates of Secure Boot"),
        _ => T("Turn on {0}", check.Name),
    };

    private static void Add(List<HealthAction> actions, string tab, string text, int points)
    {
        if (points > 0)
        {
            actions.Add(new HealthAction(tab, text, points));
        }
    }
}
