using System.Globalization;
using System.Net;
using System.Text;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Security;

/// <summary>The Secure Boot guide as one page to print. No script, no outside file; every value is encoded.</summary>
public static class SecureBootGuideDocument
{
    public static string DefaultPath { get; } = Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubWarden", "secure-boot-guide.html");

    public static string Build(SecureBootGuideViewModel guide)
    {
        ArgumentNullException.ThrowIfNull(guide);
        var page = new StringBuilder();
        page.Append("<!DOCTYPE html>\n<html lang=\"").Append(Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width\">\n<title>").Append(E(T("Turn on Secure Boot"))).Append("</title>\n<style>")
            .Append(Style).Append("</style>\n</head>\n<body>\n<h1>").Append(E(T("Turn on Secure Boot"))).Append("</h1>\n<p>").Append(E(guide.BoardText)).Append("</p>\n");

        page.Append("<h2>").Append(E(T("Before you start"))).Append("</h2>\n<ul>\n");
        if (guide.NeedsKey)
        {
            Item(page, T("Keep your recovery key at hand"), guide.KeyText);
        }

        Item(page, T("Only one system on this PC"), T("With Linux next to Windows, Secure Boot may stop it from starting."));
        page.Append("</ul>\n<h2>").Append(E(T("The steps"))).Append("</h2>\n<ol>\n");
        foreach (var step in guide.Steps)
        {
            Item(page, step.Title, step.Text);
        }

        return page.Append("</ol>\n<div><b>").Append(E(T("The PC no longer starts?"))).Append("</b><br>")
            .Append(E(T("Go back to the BIOS and set Secure Boot to Disabled: you are back where you started.")))
            .Append("</div>\n<footer>HubWarden · ").Append(E(DateTimeOffset.Now.ToString("d", CultureInfo.CurrentCulture))).Append("</footer>\n</body>\n</html>\n").ToString();
    }

    private static void Item(StringBuilder page, string title, string text) =>
        page.Append("<li><b>").Append(E(title)).Append("</b><br>").Append(E(text)).Append("</li>\n");

    private static string E(string value) => WebUtility.HtmlEncode(value);

    // Light and large: it is read on paper, next to the PC.
    private const string Style = """

        body{max-width:720px;margin:32px auto;padding:0 24px;color:#12202E;font:17px/1.5 "Segoe UI Variable Text","Segoe UI",sans-serif}
        h1{font-size:28px;margin:0}
        h2{font-size:20px;margin:28px 0 8px;color:#1F6592}
        li{margin:0 0 12px;break-inside:avoid}
        div{border:1px solid #D3DEE9;border-radius:10px;padding:14px 18px;margin-top:24px;break-inside:avoid}
        footer{margin-top:28px;color:#4C5D70;font-size:13px}
        @page{size:A4;margin:16mm}

        """;
}
