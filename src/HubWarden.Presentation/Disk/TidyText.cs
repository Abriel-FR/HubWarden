using HubWarden.Modules.Disk.Tidy;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>Words of the "Tidy up" part of the tab.</summary>
internal static class TidyText
{
    public static string Title(TidyKind kind) => kind switch
    {
        TidyKind.Custom => T("Files matching your rules"),
        TidyKind.Invoice => T("Invoices and receipts"),
        TidyKind.BankStatement => T("Bank statements"),
        TidyKind.Tax => T("Tax papers"),
        TidyKind.Benefits => T("CAF (family benefits)"),
        TidyKind.HealthInsurance => T("Health insurance"),
        TidyKind.Identity => T("Identity and family"),
        TidyKind.Health => T("Health"),
        TidyKind.Vehicle => T("Vehicle"),
        TidyKind.Travel => T("Trips and tickets"),
        TidyKind.Resume => T("CVs and job applications"),
        TidyKind.Employment => T("Job papers"),
        TidyKind.Retirement => T("Retirement"),
        TidyKind.School => T("School and studies"),
        TidyKind.Business => T("Business papers"),
        TidyKind.Quote => T("Quotes"),
        TidyKind.Association => T("Clubs and associations"),
        TidyKind.Manual => T("Manuals and warranties"),
        TidyKind.Recipe => T("Recipes"),
        TidyKind.Payslip => T("Pay slips"),
        TidyKind.Contract => T("Contracts and insurance"),
        TidyKind.Property => T("Home and property"),
        TidyKind.Training => T("Training and certificates"),
        TidyKind.Letter => T("Letters and attestations"),
        TidyKind.Presentation => T("Slide shows"),
        TidyKind.Scan => T("Scanned papers"),
        TidyKind.Picture => T("Other pictures"),
        TidyKind.Book => T("Digital books"),
        TidyKind.Photo => T("Photos"),
        TidyKind.WhatsAppImage => T("WhatsApp pictures"),
        TidyKind.Screenshot => T("Screen captures"),
        TidyKind.Video => T("Video files"),
        TidyKind.Music => T("Audio files"),
        TidyKind.Installer => T("Installers older than 30 days"),
        _ => T("ZIP and other archives older than 30 days"),
    };

    public static string Group(TidyKind kind) => kind switch
    {
        TidyKind.Photo or TidyKind.WhatsAppImage or TidyKind.Screenshot or TidyKind.Video => T("Pictures and videos"),
        TidyKind.Custom => T("Your rules"),
        TidyKind.Music => T("Music"),
        TidyKind.Presentation or TidyKind.Scan or TidyKind.Picture or TidyKind.Installer or TidyKind.Archive => T("For you to decide"),
        _ => T("Documents"),
    };

    /// <summary>What decided, in a few words.</summary>
    public static string Why(TidyMove move) => move switch
    {
        { Content: { IsOcr: true } content } => T("words found by OCR: {0}", Found(content)),
        { Content: { } content } => T("words found: {0}", Found(content)),
        { Match: not null } => T("“{0}” in the name", move.Match),
        { Kind: TidyKind.Photo } => T("photo"),
        _ => T("type of file"),
    };

    private static string Found(TidyContent content)
    {
        IEnumerable<string> words = [.. content.Words, .. content.Party is { } party ? [party] : Array.Empty<string>()];
        return string.Join(", ", content.Date is { } date ? words.Append(T("{0:yyyy-MM-dd}", date)) : words);
    }

    public static string Why(TidyKeepReason reason) => reason switch
    {
        TidyKeepReason.Recent => T("Recent: maybe still in use"),
        TidyKeepReason.Shortcut => T("Shortcut"),
        TidyKeepReason.OnlineOnly => T("Online only: it would have to be downloaded"),
        TidyKeepReason.Unfinished => T("Unfinished download or temporary file"),
        TidyKeepReason.HiddenOrLink => T("Hidden file or link"),
        TidyKeepReason.OtherDrive => T("The destination is on another drive"),
        TidyKeepReason.AlreadyThere => T("Already in the right folder"),
        TidyKeepReason.Unreadable => T("Could not be read"),
        TidyKeepReason.ReadButUnknown => T("Read, but not recognised"),
        TidyKeepReason.NoText => T("No text inside: probably a scan"),
        TidyKeepReason.Protected => T("Protected by a password"),
        TidyKeepReason.TooLarge => T("Too large to be read (over 50 MB)"),
        TidyKeepReason.ProgramFile => T("Part of a program or of a web site"),
        TidyKeepReason.Damaged => T("Damaged or abnormal file: reading stopped"),
        _ => T("Not recognised"),
    };

    /// <summary>"Documents\Invoices\EDF" for a folder below a usual one, the full path otherwise.</summary>
    public static string Place(string folder, TidyFolders folders)
    {
        foreach (var (root, name) in new[] { (folders.Documents, T("Documents")), (folders.Pictures, T("Pictures")), (folders.Videos, T("Videos")), (folders.Music, T("Music")) })
        {
            if (root.Length > 0 && (folder.Equals(root, StringComparison.OrdinalIgnoreCase)
                || folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                return name + folder[root.Length..];
            }
        }

        return folder;
    }
}
