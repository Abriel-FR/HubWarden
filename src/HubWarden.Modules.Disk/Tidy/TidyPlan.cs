namespace HubWarden.Modules.Disk.Tidy;

/// <summary>What a file was recognised as. One value = one line the user can accept or refuse.</summary>
public enum TidyKind
{
    Invoice,
    BankStatement,
    Tax,
    Benefits,
    HealthInsurance,
    Payslip,
    Contract,
    Photo,
    WhatsAppImage,
    Screenshot,
    Video,
    Music,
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
    public bool ToRecycleBin => Folder is null;

    /// <summary>Never ticked in advance: a deletion, or a move that changes what is stored online.</summary>
    public bool SelectedByDefault => !ToRecycleBin && Cloud == TidyCloud.None;
}

public sealed record TidyKept(string Path, long Size, TidyKeepReason Reason);

/// <summary>The whole suggestion. <see cref="UnreadableFolders"/> could not be listed.</summary>
public sealed record TidyPlan(IReadOnlyList<TidyMove> Moves, IReadOnlyList<TidyKept> Kept, IReadOnlyList<string> UnreadableFolders)
{
    public int FileCount => Moves.Count + Kept.Count;
}

/// <summary>Where to look and where to file. Full paths; <paramref name="CloudRoots"/> are the OneDrive folders of this PC.</summary>
public sealed record TidyFolders(
    IReadOnlyList<string> Sources, string Documents, string Pictures, string Videos, string Music, IReadOnlyList<string> CloudRoots);

/// <param name="GroupByParty">"Invoices\EDF\2026" rather than "Invoices\2026".</param>
/// <param name="ExtraParties">Suppliers added by the user.</param>
public sealed record TidyOptions(bool GroupByParty, IReadOnlyList<string> ExtraParties)
{
    public static TidyOptions Default { get; } = new(true, []);
}
