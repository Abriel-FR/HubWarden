using System.Globalization;
using HubWarden.Core.Documents;
using HubWarden.Core.Modules;
using HubWarden.Modules.Disk.Cleanup;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// Suggests where the files of a few folders could go. Read-only: nothing is moved or created here.
/// Only files directly in those folders are looked at: a subfolder is already someone's order, or a program.
/// </summary>
public static class TidyPlanner
{
    /// <summary>A supplier gets its own folder from this many files on.</summary>
    public const int PartyThreshold = 3;

    // Not in FileAttributes: files that Windows would download when read.
    private const FileAttributes OnlineOnly = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    private static readonly TimeSpan RecentAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan OldDownloadAge = TimeSpan.FromDays(30);

    private static readonly EnumerationOptions Options = new() { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0 };

    public static Task<TidyPlan> PlanAsync(
        TidyFolders folders, TidyOptions options, DateTime nowUtc, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(options);
        return OwnThread.RunAsync(() => Plan(folders, options, nowUtc, progress, cancellationToken), cancellationToken);
    }

    private static TidyPlan Plan(TidyFolders folders, TidyOptions options, DateTime nowUtc, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var found = new List<Found>();
        var kept = new List<TidyKept>();
        var unreadable = new List<string>();
        var sources = folders.Sources.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < sources.Count; i++)
        {
            progress?.Report(new ScanProgress(100.0 * i / sources.Count, $"{Path.GetFileName(sources[i])}..."));
            try
            {
                foreach (var file in new DirectoryInfo(sources[i]).EnumerateFiles("*", Options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) // Windows' own, in every folder.
                    {
                        Look(file, options, nowUtc, found, kept);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable.Add(sources[i]);
            }
        }

        var parties = found.Where(f => f.Party is not null).CountBy(f => (f.Kind, f.Party)).ToDictionary();
        var moves = new List<TidyMove>(found.Count);
        foreach (var file in found)
        {
            Place(file, file.Party is null ? 0 : parties[(file.Kind, file.Party)], folders, file.RuleFolder ?? options.Destinations.GetValueOrDefault(file.Kind), moves, kept);
        }

        return new TidyPlan(moves, kept, unreadable);
    }

    private static void Look(FileInfo file, TidyOptions options, DateTime nowUtc, List<Found> found, List<TidyKept> kept)
    {
        long size = 0;
        var changed = DateTime.MinValue;
        try
        {
            size = file.Length;
            changed = file.LastWriteTimeUtc > file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc;
            if (ReasonToKeep(file, changed, nowUtc) is { } reason)
            {
                kept.Add(new TidyKept(file.FullName, size, changed, reason));
                return;
            }

            if (TidyUserRules.Find(options.Rules, file.Name) is { } own)
            {
                found.Add(new Found(file.FullName, size, changed, TidyKind.Custom, own.Word, null, file.LastWriteTime) { RuleFolder = own.Rule.Folder });
                return;
            }

            // Safe to open: files that are only online were set aside above.
            var taken = file.Extension.ToLowerInvariant() is ".jpg" or ".jpeg" ? PhotoDate.Read(file.FullName) : null;
            var now = nowUtc.ToLocalTime();
            if (taken > now || taken?.Year < 1990)
            {
                taken = null; // Camera whose clock was never set.
            }

            var name = TidyRules.Recognize(file.Name, taken is not null);
            if (name is null or { Kind: TidyKind.Scan or TidyKind.Picture }
                && options.Readings.TryGetValue(file.FullName, out var reading) && reading.IsValidFor(changed, size))
            {
                if (reading.Content is { } content)
                {
                    var when = TidyRules.DateInName(file.Name, now) ?? content.Date ?? file.LastWriteTime;
                    found.Add(new Found(file.FullName, size, changed, content.Kind, null, options.GroupByParty ? content.Party : null, when) { Content = content, RuleFolder = content.Folder });
                    return;
                }

                if (name is null)
                {
                    kept.Add(new TidyKept(file.FullName, size, changed, ReasonAfterReading(reading.Status)));
                    return;
                }
            }

            if (name is not { } match)
            {
                kept.Add(new TidyKept(file.FullName, size, changed, TidyRules.IsProgramFile(file.Name) ? TidyKeepReason.ProgramFile : TidyKeepReason.Unknown));
                return;
            }

            if (match.Kind is TidyKind.Installer or TidyKind.Archive && nowUtc - changed < OldDownloadAge)
            {
                kept.Add(new TidyKept(file.FullName, size, changed, TidyKeepReason.Recent));
                return;
            }

            var isPicture = match.Kind is TidyKind.Photo or TidyKind.WhatsAppImage or TidyKind.Screenshot;
            var date = (isPicture ? taken : null) ?? TidyRules.DateInName(file.Name, now) ?? file.LastWriteTime;
            var party = options.GroupByParty
                ? TidyParties.Find(match.Kind, new TidyWords(Path.GetFileNameWithoutExtension(file.Name)), options.ExtraParties)
                : null;
            found.Add(new Found(file.FullName, size, changed, match.Kind, match.Match, party, date));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            kept.Add(new TidyKept(file.FullName, size, changed, TidyKeepReason.Unreadable));
        }
    }

    private static TidyKeepReason ReasonAfterReading(DocumentStatus status) => status switch
    {
        DocumentStatus.Read => TidyKeepReason.ReadButUnknown,
        DocumentStatus.NoText => TidyKeepReason.NoText,
        DocumentStatus.Protected => TidyKeepReason.Protected,
        DocumentStatus.TooLarge => TidyKeepReason.TooLarge,
        DocumentStatus.Damaged => TidyKeepReason.Damaged,
        DocumentStatus.Unreadable => TidyKeepReason.Unreadable,
        _ => TidyKeepReason.Unknown, // Not read.
    };

    private static TidyKeepReason? ReasonToKeep(FileInfo file, DateTime changedUtc, DateTime nowUtc)
    {
        // OneDrive marks its files with a reparse point too: only real links have a target.
        if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || file.LinkTarget is not null)
        {
            return TidyKeepReason.HiddenOrLink;
        }

        if ((file.Attributes & OnlineOnly) != 0)
        {
            return TidyKeepReason.OnlineOnly;
        }

        return file.Extension.ToLowerInvariant() switch
        {
            ".lnk" or ".url" or ".website" or ".appref-ms" => TidyKeepReason.Shortcut,
            ".crdownload" or ".part" or ".partial" or ".download" or ".tmp" => TidyKeepReason.Unfinished,
            _ when nowUtc - changedUtc < RecentAge => TidyKeepReason.Recent,
            _ => null,
        };
    }

    private static void Place(Found file, int partyFiles, TidyFolders folders, string? chosen, List<TidyMove> moves, List<TidyKept> kept)
    {
        if (file.Kind is TidyKind.Installer or TidyKind.Archive)
        {
            moves.Add(new TidyMove(file.Path, file.Size, file.ChangedUtc, file.Kind, null, true, file.Match, null, TidyCloud.None));
            return;
        }

        var root = chosen ?? file.Kind switch
        {
            TidyKind.Photo or TidyKind.WhatsAppImage or TidyKind.Screenshot or TidyKind.Picture => folders.Pictures,
            TidyKind.Video => folders.Videos,
            TidyKind.Music => folders.Music,
            _ => folders.Documents,
        };

        // Windows gave no such folder.
        if (!Path.IsPathFullyQualified(root))
        {
            kept.Add(new TidyKept(file.Path, file.Size, file.ChangedUtc, TidyKeepReason.Unknown));
            return;
        }

        // Within a drive a move is a simple rename: no copy that could fail halfway.
        if (!SameDrive(file.Path, root))
        {
            kept.Add(new TidyKept(file.Path, file.Size, file.ChangedUtc, TidyKeepReason.OtherDrive));
            return;
        }

        var (folder, exists, party) = Destination(file, partyFiles, root, chosen is not null);
        if (string.Equals(Path.GetDirectoryName(file.Path), folder, StringComparison.OrdinalIgnoreCase))
        {
            kept.Add(new TidyKept(file.Path, file.Size, file.ChangedUtc, TidyKeepReason.AlreadyThere));
            return;
        }

        var cloud = (IsIn(folders.CloudRoots, file.Path), IsIn(folders.CloudRoots, folder)) switch
        {
            (false, true) => TidyCloud.Enters,
            (true, false) => TidyCloud.Leaves,
            _ => TidyCloud.None,
        };
        moves.Add(new TidyMove(file.Path, file.Size, file.ChangedUtc, file.Kind, folder, exists, file.Match, party, cloud) { Content = file.Content });
    }

    private static (string Folder, bool Exists, string? Party) Destination(Found file, int partyFiles, string root, bool isChosen)
    {
        var at = new Walk(root, Directory.Exists(root));
        foreach (var names in isChosen ? [] : FoldersOf(file.Kind))
        {
            at = at.Into(names);
        }

        string? party = null;
        if (file.Party is not null)
        {
            var own = at.Into([file.Party]);
            if (own.Exists || partyFiles >= PartyThreshold)
            {
                (at, party) = (own, file.Party);
            }
        }

        if (file.Kind is not (TidyKind.Custom or TidyKind.Music or TidyKind.Contract or TidyKind.Property or TidyKind.Training
            or TidyKind.Identity or TidyKind.Vehicle or TidyKind.Resume or TidyKind.Picture or TidyKind.Book
            or TidyKind.Employment or TidyKind.Retirement or TidyKind.Association or TidyKind.Manual or TidyKind.Recipe))
        {
            at = at.Into([file.Date.ToString("yyyy", CultureInfo.InvariantCulture)]);
        }

        if (file.Kind == TidyKind.Photo)
        {
            at = at.Into([file.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture)]);
        }

        return (at.Path, at.Exists, party);
    }

    /// <summary>
    /// Folder names, level by level. The first is used for a new folder, in the language of the app;
    /// the others are looked for first, so that changing the language does not split the files in two.
    /// </summary>
    private static string[][] FoldersOf(TidyKind kind) => kind switch
    {
        TidyKind.Invoice => [[T("Invoices"), "Invoices", "Factures"]],
        TidyKind.BankStatement => [[T("Bank"), "Bank", "Banque"]],
        TidyKind.Tax => [[T("Administrative"), "Administrative", "Administratif"], [T("Taxes"), "Taxes", "Impôts"]],
        TidyKind.Benefits => [[T("Administrative"), "Administrative", "Administratif"], ["CAF"]],
        TidyKind.HealthInsurance => [[T("Administrative"), "Administrative", "Administratif"], ["Ameli"]],
        TidyKind.Identity => [[T("Administrative"), "Administrative", "Administratif"], [T("Identity and family"), "Identity and family", "Identité et famille"]],
        TidyKind.Health => [[T("Health"), "Health", "Santé"]],
        TidyKind.Vehicle => [[T("Vehicle"), "Vehicle", "Véhicule"]],
        TidyKind.Travel => [[T("Trips"), "Trips", "Voyages"]],
        TidyKind.Resume => [[T("Work"), "Work", "Travail"], ["CV"]],
        TidyKind.Employment => [[T("Work"), "Work", "Travail"], [T("Job"), "Job", "Emploi"]],
        TidyKind.Retirement => [[T("Administrative"), "Administrative", "Administratif"], [T("Retirement"), "Retirement", "Retraite"]],
        TidyKind.School => [[T("School"), "School", "Scolarité"]],
        TidyKind.Business => [[T("Business"), "Business", "Entreprise"]],
        TidyKind.Quote => [[T("Quotes"), "Quotes", "Devis"]],
        TidyKind.Association => [["Associations"]],
        TidyKind.Manual => [[T("Manuals"), "Manuals", "Notices"]],
        TidyKind.Recipe => [[T("Recipes"), "Recipes", "Recettes"]],
        TidyKind.Payslip => [[T("Work"), "Work", "Travail"], [T("Payslips"), "Payslips", "Paie"]],
        TidyKind.Contract => [[T("Contracts"), "Contracts", "Contrats"]],
        TidyKind.Property => [[T("Property"), "Property", "Immobilier"]],
        TidyKind.Training => [[T("Training"), "Training", "Formations"]],
        TidyKind.Letter => [[T("Letters"), "Letters", "Courriers"]],
        TidyKind.Presentation => [[T("Presentations"), "Presentations", "Présentations"]],
        TidyKind.Scan => [["Scans"]],
        TidyKind.Photo => [["Photos"]],
        TidyKind.WhatsAppImage => [["WhatsApp"]],
        TidyKind.Screenshot => [[T("Screenshots"), "Screenshots", "Captures d’écran"]], // Windows creates "Screenshots" itself.
        TidyKind.Book => [[T("Books"), "Books", "Livres"]],
        TidyKind.Music or TidyKind.Picture => [[T("To sort"), "To sort", "À trier"]],
        _ => [],
    };

    private static bool SameDrive(string a, string b) => string.Equals(Drive(a), Drive(b), StringComparison.OrdinalIgnoreCase);

    private static string Drive(string path) => Path.GetPathRoot(Path.GetFullPath(path)) ?? string.Empty;

    private static bool IsIn(IReadOnlyList<string> roots, string path) => roots.Any(r =>
        !string.IsNullOrWhiteSpace(r) && path.StartsWith(Path.TrimEndingDirectorySeparator(r) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    private sealed record Found(string Path, long Size, DateTime ChangedUtc, TidyKind Kind, string? Match, string? Party, DateTime Date)
    {
        public TidyContent? Content { get; init; }

        public string? RuleFolder { get; init; }
    }

    /// <summary>Goes down the destination, reusing a folder that already has the name whatever its case and accents.</summary>
    private readonly record struct Walk(string Path, bool Exists = true)
    {
        public Walk Into(string[] names)
        {
            if (Exists)
            {
                try
                {
                    // A link leads somewhere else: not reused.
                    var folders = new DirectoryInfo(Path).EnumerateDirectories().Where(d => d.LinkTarget is null).ToList();
                    foreach (var name in names)
                    {
                        if (folders.Find(d => TidyWords.SameName(d.Name, name)) is { } existing)
                        {
                            return new Walk(existing.FullName);
                        }
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Not listed: treated as new, and checked again when moving.
                }
            }

            return new Walk(System.IO.Path.Join(Path, names[0]), false);
        }
    }
}
