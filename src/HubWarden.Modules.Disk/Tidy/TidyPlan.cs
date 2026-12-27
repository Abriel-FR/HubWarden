using HubWarden.Core.Settings;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>What a file was recognised as. One value = one line the user can accept or refuse.</summary>
public enum TidyKind
{
    /// <summary>Matches a rule written by the user.</summary>
    Custom,
    Invoice,
    BankStatement,
    Tax,
    Benefits,
    HealthInsurance,
    Identity,
    Health,
    Vehicle,
    Travel,
    Resume,
    Employment,
    Retirement,
    School,
    Business,
    Quote,
    Association,
    Manual,
    Recipe,
    Payslip,
    Contract,
    Property,
    Training,
    Letter,
    Photo,
    WhatsAppImage,
    Screenshot,
    Video,
    Music,
    Presentation,
    Scan,

    /// <summary>Any other picture: saved from the web, drawn, edited... or a paper with a name that says nothing.</summary>
    Picture,
    Book,
    Installer,
    Archive,
}

/// <summary>Why a file stays where it is.</summary>
public enum TidyKeepReason
{
    Unknown,
    Recent,
    Shortcut,
    OnlineOnly,
    Unfinished,
    HiddenOrLink,
    OtherDrive,
    AlreadyThere,
    Unreadable,

    /// <summary>Its text was read, but says too little.</summary>
    ReadButUnknown,

    /// <summary>Nothing but pictures inside: usually a scan.</summary>
    NoText,
    Protected,
    TooLarge,

    /// <summary>Damaged or abnormal: the reader gave up.</summary>
    Damaged,

    /// <summary>Part of a program, a game or a web site: moving it could break something.</summary>
    ProgramFile,
}

/// <summary>What a move means for a folder synchronised with OneDrive.</summary>
public enum TidyCloud
{
    None,

    /// <summary>The file would be sent online.</summary>
    Enters,

    /// <summary>The file would no longer be saved online.</summary>
    Leaves,
}

/// <summary>One suggested move. Nothing is done until the user confirms.</summary>
/// <param name="Folder">Full path of the destination folder, or null for the Recycle Bin.</param>
/// <param name="FolderExists">False when the folder would have to be created.</param>
/// <param name="Match">The words of the name that decided, or null when the type or the photo date did.</param>
/// <param name="Party">Supplier, bank or organisation recognised in the name.</param>
/// <param name="ChangedUtc">Last change seen by the scan: checked again just before moving.</param>
public sealed record TidyMove(
    string Path, long Size, DateTime ChangedUtc, TidyKind Kind, string? Folder, bool FolderExists, string? Match, string? Party, TidyCloud Cloud)
{
    /// <summary>Set when the text of the file decided, not its name: the user has to check.</summary>
    public TidyContent? Content { get; init; }

    public bool ToRecycleBin => Folder is null;

    /// <summary>Never ticked in advance: a deletion, a move that changes what is stored online, or a file known by its type or its text only.</summary>
    public bool SelectedByDefault => Content is null && !ToRecycleBin && Cloud == TidyCloud.None && Kind is not (TidyKind.Presentation or TidyKind.Scan or TidyKind.Picture);
}

/// <summary>A file left in place, and why.</summary>
/// <param name="ChangedUtc">Last change seen by the scan.</param>
public sealed record TidyKept(string Path, long Size, DateTime ChangedUtc, TidyKeepReason Reason);

/// <summary>The whole suggestion. <see cref="UnreadableFolders"/> could not be listed.</summary>
public sealed record TidyPlan(IReadOnlyList<TidyMove> Moves, IReadOnlyList<TidyKept> Kept, IReadOnlyList<string> UnreadableFolders)
{
    public int FileCount => Moves.Count + Kept.Count;
}

/// <summary>Where to look and where to file. Full paths; <paramref name="CloudRoots"/> are the OneDrive folders of this PC.</summary>
public sealed record TidyFolders(
    IReadOnlyList<string> Sources, string Documents, string Pictures, string Videos, string Music, IReadOnlyList<string> CloudRoots)
{
    private static readonly string[] CloudVariables = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];

    /// <summary>Usual folders of the signed-in user, wherever Windows or OneDrive put them.</summary>
    /// <param name="downloads">Given by Windows: .NET does not know this folder. Null if not found.</param>
    public static TidyFolders ForCurrentUser(string? downloads)
    {
        static string F(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        return new TidyFolders(
            [.. new[] { downloads, F(Environment.SpecialFolder.DesktopDirectory) }.OfType<string>().Where(Path.IsPathFullyQualified)],
            F(Environment.SpecialFolder.MyDocuments),
            F(Environment.SpecialFolder.MyPictures),
            F(Environment.SpecialFolder.MyVideos),
            F(Environment.SpecialFolder.MyMusic),
            [.. CloudVariables.Select(Environment.GetEnvironmentVariable).OfType<string>()
                .Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }
}

/// <summary>A supplier, bank or organisation added by the user: the words to look for in a name, and the folder to use.</summary>
public sealed record TidyParty(string Words, string Folder)
{
    /// <summary>Reads "Dupont" or "EDF = Electricity", one per line. A line that cannot be a folder name is left out.</summary>
    public static IReadOnlyList<TidyParty> Parse(string? text) =>
    [
        .. (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('=', 2, StringSplitOptions.TrimEntries))
            .Select(parts => new TidyParty(parts[0], parts[^1]))
            .Where(p => p.Words.Any(char.IsLetterOrDigit) && TidyParties.IsFolderName(p.Folder)),
    ];
}

/// <summary>Choices of the user that change the plan.</summary>
/// <param name="GroupByParty">"Invoices\EDF\2026" rather than "Invoices\2026".</param>
/// <param name="ExtraParties">Suppliers added by the user.</param>
/// <param name="Destinations">Folders the user chose instead of the usual ones. Suppliers and years still go below.</param>
public sealed record TidyOptions(bool GroupByParty, IReadOnlyList<TidyParty> ExtraParties, IReadOnlyDictionary<TidyKind, string> Destinations)
{
    public TidyOptions(bool groupByParty, IReadOnlyList<TidyParty> extraParties)
        : this(groupByParty, extraParties, new Dictionary<TidyKind, string>())
    {
    }

    /// <summary>What was read inside the files, by full path. Only used for those whose name is not enough.</summary>
    public IReadOnlyDictionary<string, TidyReading> Readings { get; init; } = new Dictionary<string, TidyReading>();

    /// <summary>Rules written by the user: they come before everything HubWarden recognises by itself.</summary>
    public IReadOnlyList<TidyUserRule> Rules { get; init; } = [];

    public static TidyOptions Default { get; } = new(true, []);
}
