namespace HubWarden.Core.Documents;

/// <summary>How reading a document ended.</summary>
public enum DocumentStatus
{
    Read,

    /// <summary>Nothing but pictures, usually a scan.</summary>
    NoText,

    /// <summary>Needs a password.</summary>
    Protected,

    TooLarge,

    /// <summary>Damaged or abnormal: the reader refused it, crashed or took too long.</summary>
    Damaged,

    /// <summary>Windows has no text recognition for the languages of the user.</summary>
    NoOcr,

    /// <summary>The app itself could not open the file (in use, access refused).</summary>
    Unreadable,

    /// <summary>The reader could not start: missing, or stopped by an antivirus or by Windows. No use trying the next file.</summary>
    ReaderBlocked,
}

/// <summary>The start of the text of a document. Kept in memory only: never logged, never written to disk.</summary>
public sealed record DocumentText(DocumentStatus Status, string Text)
{
    /// <summary>The text was recognised in a picture: letters may be wrong.</summary>
    public bool IsOcr { get; init; }

    public static DocumentText Without(DocumentStatus status) => new(status, string.Empty);
}

/// <summary>Reads the start of the text of a document without trusting the document.</summary>
public interface IDocumentReader
{
    /// <summary>Never throws for a bad document: the status says why it could not be read.</summary>
    /// <param name="useOcr">Also recognise the text of pictures and scans: slower and less reliable.</param>
    Task<DocumentText> ReadAsync(string path, bool useOcr, CancellationToken cancellationToken);
}
