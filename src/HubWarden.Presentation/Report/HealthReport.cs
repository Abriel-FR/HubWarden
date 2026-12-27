using System.Globalization;
using System.Net;
using System.Text;
using HubWarden.Core.Health;
using HubWarden.Modules.Disk;
using HubWarden.Presentation.Disk;
using HubWarden.Presentation.Home;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Report;

/// <summary>Who the report is for.</summary>
public enum ReportAudience
{
    /// <summary>Everything Home knows.</summary>
    Owner,

    /// <summary>For a forum or a stranger: no name of the PC, a program, a device or a folder.</summary>
    Sharing,
}

/// <summary>
/// The health report: one HTML page with everything inside, made from what Home already shows (same words, same score).
/// No script, no link, no external file, and a policy in the page that forbids them, so opening it contacts nobody.
/// Every value is encoded: a program or folder name cannot add anything to the page.
/// </summary>
public static class HealthReport
{
    private const int LongestSummary = 180;

    public static string Build(HomeViewModel home, ReportAudience audience, string version, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(home);
        var sharing = audience == ReportAudience.Sharing;
        var page = new StringBuilder();
        page.Append("<!DOCTYPE html>\n<html lang=\"").Append(Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width\">\n<title>").Append(E(T("PC health report"))).Append("</title>\n<style>")
            .Append(Style).Append("</style>\n</head>\n<body>\n<main>\n");

        page.Append("<header>").Append(Logo()).Append("<b>Hub<span>Warden</span></b><p>")
            .Append(E(now.ToLocalTime().ToString("f", CultureInfo.CurrentCulture))).Append("<br>HubWarden ").Append(E(version)).Append("</p></header>\n");
        page.Append("<h1>").Append(E(T("PC health report"))).Append("</h1>\n<p class=\"sub\">").Append(E(MachineLine(home, sharing))).Append("</p>\n");

        AddScore(page, home);
        AddSummary(page, home);
        AddPrograms(page, home, sharing);
        AddDevices(page, home, sharing);
        AddProtections(page, home, sharing);
        AddDrives(page, home);
        if (!sharing)
        {
            AddFolders(page, home);
        }

        page.Append("<footer>").Append(E(T("Report made on this PC by HubWarden. Nothing was sent."))).Append(' ')
            .Append(E(sharing
                ? T("Version to share: names of the PC, programs, devices and folders removed.")
                : T("It names this PC, its vulnerable programs and its folders: to give it to someone, prefer the version to share.")))
            .Append("</footer>\n</main>\n</body>\n</html>\n");
        return page.ToString();
    }

    private static string MachineLine(HomeViewModel home, bool sharing)
    {
        if (home.Machine is not { } machine)
        {
            return string.Empty;
        }

        string[] parts = [sharing ? string.Empty : machine.ComputerName, machine.OperatingSystem, home.Processor, home.Memory, home.Graphics];
        return string.Join(" · ", parts.Where(p => p.Length > 0));
    }

    private static void AddScore(StringBuilder page, HomeViewModel home)
    {
        // The home ring: one sector per area, filled to its score.
        page.Append("<div class=\"score\"><svg viewBox=\"0 0 132 132\" fill=\"none\" stroke-width=\"10\">");
        var start = 3;
        foreach (var area in home.Areas)
        {
            page.Append("<path stroke=\"#C2D0DE\" d=\"").Append(Arc(start, 66)).Append("\"/>");
            if (area.Score is > 0 and var score)
            {
                var colour = area.Kind switch { "Warning" => "#8F5A06", "Critical" => "#C92F42", _ => "#0E7750" };
                page.Append("<path stroke=\"").Append(colour).Append("\" d=\"").Append(Arc(start, 66.0 * Math.Min(score, 100) / 100)).Append("\"/>");
            }

            start += 72;
        }

        page.Append("<text x=\"66\" y=\"74\" text-anchor=\"middle\">").Append(E(home.ScoreText))
            .Append("</text><text x=\"66\" y=\"92\" text-anchor=\"middle\">/ 100</text></svg>\n<div><h2>")
            .Append(E(home.ScoreLabel)).Append("</h2><p>").Append(E(home.ScoreDetail)).Append("</p>");
        if (home.HasScore && home.Health.Actions.Count > 0)
        {
            page.Append("<ol>");
            foreach (var action in home.Health.Actions)
            {
                page.Append("<li>").Append(E(action.Text)).Append("<span>+").Append(action.Points.ToString(CultureInfo.InvariantCulture)).Append("</span></li>");
            }

            page.Append("</ol>");
        }

        page.Append("</div></div>\n");
    }

    // SVG path, clockwise, in degrees from 12 o'clock.
    private static string Arc(double start, double sweep)
    {
        static string At(double degrees)
        {
            var angle = degrees * Math.PI / 180;
            return string.Create(CultureInfo.InvariantCulture, $"{66 + (56 * Math.Sin(angle)):0.##} {66 - (56 * Math.Cos(angle)):0.##}");
        }

        return $"M{At(start)}A56 56 0 0 1 {At(start + sweep)}";
    }

    private static void AddSummary(StringBuilder page, HomeViewModel home)
    {
        var s = home.Snapshot;
        var hasDatabase = home.HasVulnerabilityDatabase;
        AddTable(page, T("Summary"), null, [T("Area"), T("Status"), T("Details"), T("Checked")],
        [
            [
                Text(T("Storage")),
                Pill(home.DiskKind, home.DiskState),
                Text(s.Disk is { } disk ? T("{0} {1:P0} full", disk.Root.TrimEnd('\\'), disk.UsedRatio) : string.Empty),
                Text(Date(s.Disk?.CheckedAt)),
            ],
            [
                Text(T("Drivers")),
                Pill(home.DriverKind, home.DriverState),
                Text(s.Drivers is { } drivers
                    ? string.Join(", ", N(drivers.Total, "{0} driver", "{0} drivers"), N(drivers.Problems, "{0} with a problem", "{0} with a problem"), N(drivers.Old, "{0} old driver without update", "{0} old drivers without update"))
                    : string.Empty),
                Text(Date(s.Drivers?.CheckedAt)),
            ],
            [
                Text(T("Vulnerabilities")),
                Pill(home.VulnerabilityKind, home.VulnerabilityState),
                Text(hasDatabase && s.Vulnerabilities is { } flaws
                    ? string.Join(", ", N(flaws.Programs, "{0} vulnerable program", "{0} vulnerable programs"), T("{0} to check", flaws.ToCheck))
                    : string.Empty),
                Text(Date(hasDatabase ? s.Vulnerabilities?.CheckedAt : null)),
            ],
            [
                Text(T("Registry")),
                Pill(home.RegistryKind, home.RegistryState),
                Text(s.Registry is { } registry
                    ? string.Join(", ", N(registry.Safe, "{0} entry safe to remove", "{0} entries safe to remove"), T("{0} to check", registry.ToCheck))
                    : string.Empty),
                Text(Date(s.Registry?.CheckedAt)),
            ],
        ]);
    }

    private static void AddPrograms(StringBuilder page, HomeViewModel home, bool sharing)
    {
        if (home.Snapshot.Vulnerabilities is not { DatabaseDate: not null, Programs: > 0 } flaws)
        {
            return;
        }

        var title = T("Programs to update");
        if (sharing)
        {
            AddNote(page, title, T("The names are hidden in this version: a list of flaws mostly helps an attacker."));
            return;
        }

        if (flaws.Affected is not { Count: > 0 } affected)
        {
            AddNote(page, title, T("Refresh Home before the next export to list them here."));
            return;
        }

        AddTable(page, title, home.FlawsSource, [T("Program"), T("Severity"), T("Main flaw"), T("Fixed in"), T("Flaws")],
            affected.Select(p =>
            {
                var row = new FlawRow(p.Worst);
                return new[]
                {
                    Text(p.Name.Contains(p.Version, StringComparison.OrdinalIgnoreCase) ? p.Name : $"{p.Name} {p.Version}"),
                    Pill(row.Kind, row.Severity),
                    Text($"{row.CveId} · {Shorten(row.Summary)}"),
                    Text(p.FixedVersion ?? "–"),
                    Text(p.Flaws.ToString(CultureInfo.CurrentCulture)),
                };
            }));
    }

    private static void AddDevices(StringBuilder page, HomeViewModel home, bool sharing)
    {
        // Device names can hold a person's name (Bluetooth): never in the version to share.
        if (!sharing && home.Snapshot.Drivers?.ProblemDevices is { Count: > 0 } devices)
        {
            AddTable(page, T("Devices with a driver problem"), null, [T("Device"), T("Status")], devices.Select(d => new[] { Text(d), Pill("Critical", T("Device problem")) }));
        }
    }

    private static void AddProtections(StringBuilder page, HomeViewModel home, bool sharing)
    {
        if (home.SecurityChecks.Count > 0)
        {
            // The detail of the antivirus is its name: one more thing an attacker would like to know.
            AddTable(page, T("Windows security"), T("as reported by Windows on this PC"), [T("Protection"), T("Status"), T("Details")],
                home.SecurityChecks.Select(c => new[]
                {
                    Text(c.Name),
                    Pill(c.Kind, c.StateText),
                    Text((sharing && c.Check.Id == "antivirus") || c.Detail == c.StateText ? string.Empty : c.Detail),
                }));
        }
    }

    private static void AddDrives(StringBuilder page, HomeViewModel home)
    {
        if (home.Snapshot.Drives is { Drives.Count: > 0 } drives)
        {
            var disks = home.Machine?.Disks ?? [];
            AddTable(page, T("Health of the drives"), null, [T("Drive"), T("Status"), T("Details"), T("Free space")],
                drives.Drives.Select(d =>
                {
                    var label = DriveHealthText.Label(d.State);
                    var detail = d.Line.StartsWith(label, StringComparison.Ordinal) ? d.Line[label.Length..].TrimStart(' ', '·') : d.Line;
                    var space = disks.FirstOrDefault(x => string.Equals(x.Root, d.Root, StringComparison.OrdinalIgnoreCase));
                    return new[]
                    {
                        Text(d.Root.TrimEnd('\\')),
                        Pill(DriveHealthText.Kind(d.State), label),
                        Text(detail),
                        Text(space is null ? "–" : T("{0} of {1}", ByteSize.Format(space.FreeBytes), ByteSize.Format(space.TotalBytes))),
                    };
                }));
        }
    }

    private static void AddFolders(StringBuilder page, HomeViewModel home)
    {
        if (home.TopFolders.Count > 0)
        {
            AddTable(page, T("Largest folders"), null, [T("Folder"), T("Size")], home.TopFolders.Select(f => new[] { Text(f.Path), Text(f.Size) }));
        }
    }

    private static void AddTable(StringBuilder page, string title, string? source, string[] columns, IEnumerable<string[]> rows)
    {
        page.Append("<section><h2>").Append(E(title));
        if (source is not null)
        {
            page.Append(" <small>").Append(E(source)).Append("</small>");
        }

        page.Append("</h2>\n<table><thead><tr>");
        foreach (var column in columns)
        {
            page.Append("<th>").Append(E(column)).Append("</th>");
        }

        page.Append("</tr></thead><tbody>\n");
        foreach (var row in rows)
        {
            page.Append("<tr>");
            foreach (var cell in row)
            {
                page.Append("<td>").Append(cell).Append("</td>");
            }

            page.Append("</tr>\n");
        }

        page.Append("</tbody></table></section>\n");
    }

    private static void AddNote(StringBuilder page, string title, string text) =>
        page.Append("<section><h2>").Append(E(title)).Append("</h2>\n<p class=\"sub\">").Append(E(text)).Append("</p></section>\n");

    private static string Text(string value) => E(value);

    private static string Pill(string kind, string text) => $"<span class=\"pill {kind}\">{E(text)}</span>";

    private static string E(string value) => WebUtility.HtmlEncode(value);

    private static string Date(DateTimeOffset? checkedAt) => checkedAt?.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) ?? "–";

    private static string Shorten(string text)
    {
        if (text.Length <= LongestSummary)
        {
            return text;
        }

        var cut = text.LastIndexOf(' ', LongestSummary);
        return text[..(cut > 0 ? cut : LongestSummary)] + "…";
    }

    private static string Logo()
    {
        using var stream = typeof(HealthReport).Assembly.GetManifestResourceStream("logo.svg")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // Light theme of docs/design.md, made for paper too (A4).
    private const string Style = """

        :root{--ink:#12202E;--mute:#4C5D70;--line:#D3DEE9;--azur:#1F6592}
        *{box-sizing:border-box}
        body{margin:0;background:#F1F5F9;color:var(--ink);font:14px/1.45 "Segoe UI Variable Text","Segoe UI",sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}
        main{max-width:860px;margin:24px auto;background:#fff;border:1px solid var(--line);border-radius:12px;padding:36px 44px}
        header{display:flex;align-items:center;gap:12px;padding-bottom:18px;border-bottom:1px solid var(--line)}
        header svg{width:40px;height:40px}
        header b{font-size:20px}
        header b span{color:var(--azur)}
        header p{margin:0 0 0 auto;text-align:right;color:var(--mute);font-size:13px}
        h1{font-size:26px;margin:24px 0 2px;font-weight:600}
        h2{font-size:17px;margin:30px 0 8px;font-weight:600;break-after:avoid}
        h2 small{font-weight:400;color:var(--mute);font-size:13px;margin-left:8px}
        .sub{color:var(--mute);margin:0}
        .score{display:grid;grid-template-columns:132px 1fr;gap:28px;align-items:center;background:#E4EDF5;border-radius:12px;padding:22px 26px;margin-top:20px}
        .score text{font:600 34px "Segoe UI Variable Display","Segoe UI",sans-serif;fill:var(--ink)}
        .score text+text{font-size:11px;font-weight:400;fill:var(--mute)}
        .score h2{margin:0 0 2px;font-size:20px}
        .score p{margin:0}
        ol{list-style:none;margin:12px 0 0;padding:0}
        ol li{display:flex;gap:12px;padding:6px 0;border-top:1px solid #C9D6E3}
        ol li span{margin-left:auto;white-space:nowrap;color:var(--azur);font-weight:600}
        table{width:100%;border-collapse:collapse}
        td,th{padding:8px 14px 8px 0;border-top:1px solid var(--line);text-align:left;vertical-align:top;overflow-wrap:anywhere}
        th{color:var(--mute);font-weight:400;font-size:12px;border:0;padding-bottom:4px;white-space:nowrap}
        td:first-child{font-weight:600}
        td:last-child:not(:nth-child(-n+3)),th:last-child:not(:nth-child(-n+3)){text-align:right;padding-right:0;white-space:nowrap}
        td:nth-child(2):last-child,th:nth-child(2):last-child{text-align:right;padding-right:0}
        tr{break-inside:avoid}
        .pill{display:inline-block;border-radius:99px;padding:2px 10px;font-size:12px;font-weight:600;white-space:nowrap;color:var(--mute);background:#4C5D701A}
        .Good{color:#0E7750;background:#0E77501C}
        .Warning{color:#8F5A06;background:#8F5A061F}
        .Critical{color:#C92F42;background:#C92F421A}
        footer{margin-top:32px;padding-top:14px;border-top:1px solid var(--line);color:var(--mute);font-size:12px}
        @page{size:A4;margin:14mm}
        @media print{body{background:#fff}main{margin:0;border:0;padding:0;max-width:none}}
        @media(max-width:640px){main{padding:20px;margin:0;border-radius:0}.score{grid-template-columns:1fr}.score svg{width:132px}}

        """;
}
