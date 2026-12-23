using HubWarden.Core.Health;

namespace HubWarden.Presentation.Home;

/// <summary>One thing that lowers the score, with the tab that fixes it.</summary>
public sealed record HealthAction(string TabId, string Text, int Points);

/// <summary>Score out of 100, the actions behind it and a state per tab.</summary>
public sealed record HealthResult(int Score, IReadOnlyList<HealthAction> Actions, IReadOnlyDictionary<string, string> TabKinds, IReadOnlyList<string> Stale)
{
    /// <summary>docs/design.md score rings: 0-69 critical, 70-84 warning, 85-100 good.</summary>
    public string Kind => Score >= 85 ? "Good" : Score >= 70 ? "Warning" : "Critical";

    public string Label => Score >= 85 ? "Good shape" : Score >= 70 ? "Needs attention" : "At risk";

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

    /// <summary>Action target that opens the Windows Security app instead of a HubWarden tab.</summary>
    public const string WindowsSecurity = "windows-security";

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
            Add(actions, "cve", cve.Exploited == 1 ? "Update the program with an actively exploited flaw" : $"Update the {cve.Exploited} programs with actively exploited flaws", exploited);
            Add(actions, "cve", cve.Programs - cve.Exploited == 1 ? "Update 1 program with known flaws" : $"Update {cve.Programs - cve.Exploited} programs with known flaws", other);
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
            Add(actions, "drivers", drivers.Problems == 1 ? "Fix 1 device with a driver problem" : $"Fix {drivers.Problems} devices with a driver problem", Math.Min(10, drivers.Problems * 5));
            kinds["drivers"] = drivers.Problems > 0 ? "Warning" : "Good";
        }
        else if (snapshot.Drivers is null)
        {
            Fresh("drivers", null);
        }

        if (snapshot.Registry is { } registry && Fresh("registry", registry.CheckedAt))
        {
            Add(actions, "registry", registry.Hijackable == 1 ? "Remove 1 entry that malware could use" : $"Remove {registry.Hijackable} entries that malware could use", Math.Min(10, registry.Hijackable * 5));
            var leftovers = registry.Safe - registry.Hijackable;
            Add(actions, "registry", $"Clean {leftovers} registry leftovers", Math.Min(5, (leftovers + 9) / 10));
            kinds["registry"] = registry.Hijackable > 0 ? "Warning" : "Good";
        }
        else if (snapshot.Registry is null)
        {
            Fresh("registry", null);
        }

        if (snapshot.Disk is { } disk && Fresh("disk", disk.CheckedAt))
        {
            var points = disk.UsedRatio >= 0.95 ? 10 : disk.UsedRatio >= 0.9 ? 5 : 0;
            Add(actions, "disk", $"Free up space on {disk.Root.TrimEnd('\\')} ({disk.UsedRatio:P0} full)", points);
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
                Add(actions, "disk", $"Back up your files on {names} now: the drive has a serious problem", 25);
                kinds["disk"] = "Critical";
            }
            else if (worst == DriveHealthState.Watch)
            {
                Add(actions, "disk", $"Keep an eye on the health of {names}", 5);
                kinds["disk"] = kinds["disk"] == "Critical" ? "Critical" : "Warning";
            }
        }

        if (snapshot.Security is { } security && Fresh("security", security.CheckedAt))
        {
            foreach (var check in security.Checks)
            {
                var full = check.Id switch
                {
                    "antivirus" => 20,
                    "firewall" => 10,
                    "uac" => 10,
                    "updates" => 5,
                    "secureboot" => 4,
                    _ => 0,
                };
                var points = check.State switch
                {
                    SecurityState.Off => full,
                    SecurityState.Warning => full / 2,
                    _ => 0,
                };
                Add(actions, WindowsSecurity, $"Turn on {check.Name}", points);
            }

            kinds["security"] = security.Checks.Any(c => c.State == SecurityState.Off) ? "Critical"
                : security.Checks.Any(c => c.State == SecurityState.Warning) ? "Warning" : "Good";
        }

        var ordered = actions.OrderByDescending(a => a.Points).ToList();
        return new HealthResult(Math.Max(0, 100 - ordered.Sum(a => a.Points)), ordered, kinds, stale);
    }

    private static void Add(List<HealthAction> actions, string tab, string text, int points)
    {
        if (points > 0)
        {
            actions.Add(new HealthAction(tab, text, points));
        }
    }
}
