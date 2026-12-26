namespace HubWarden.Core.Documents;

/// <summary>Closed list of what the isolated reader understands. The name is its only argument.</summary>
public enum DocumentFormat
{
    Pdf,
    Word,
    OpenDocument,
    PlainText,
}

/// <summary>Exit codes of HubWarden.Reader.exe. Anything else is a crash.</summary>
public enum ReaderExitCode
{
    Read = 0,
    InvalidArguments = 10,
    NoText = 11,
    Protected = 12,
    Damaged = 13,
}

/// <summary>What the app and the isolated reader agree on.</summary>
public static class DocumentFormats
{
    /// <summary>Larger files are not read at all.</summary>
    public const int MaxFileSize = 50 * 1024 * 1024;

    /// <summary>Only the start of a document is needed to recognise it.</summary>
    public const int MaxTextLength = 12_000;

    public static DocumentFormat? Of(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => DocumentFormat.Pdf,
        ".docx" => DocumentFormat.Word,
        ".odt" => DocumentFormat.OpenDocument,
        ".txt" => DocumentFormat.PlainText,
        _ => null,
    };
}
