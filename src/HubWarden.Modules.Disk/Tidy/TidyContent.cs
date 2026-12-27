using HubWarden.Core.Documents;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>What the text of a document says about it.</summary>
/// <param name="Words">The words that decided, from our own lists or the rules of the user: never a piece of the document itself.</param>
/// <param name="Party">Supplier, bank or organisation.</param>
/// <param name="Date">Date of the document, null if none was found.</param>
public sealed record TidyContent(TidyKind Kind, IReadOnlyList<string> Words, string? Party, DateTime? Date)
{
    /// <summary>Recognised in a picture: letters may be wrong.</summary>
    public bool IsOcr { get; init; }

    /// <summary>Folder of the user's rule that matched, null when our own lists decided.</summary>
    public string? Folder { get; init; }
}

/// <summary>Result of reading one file, valid as long as the file does not change.</summary>
/// <param name="Content">Null when the text was read but says too little, or was not read.</param>
public sealed record TidyReading(DateTime ChangedUtc, long Size, DocumentStatus Status, TidyContent? Content)
{
    /// <summary>The text recognition was tried: no use trying again.</summary>
    public bool OcrTried { get; init; }

    public bool IsValidFor(DateTime changedUtc, long size) => ChangedUtc == changedUtc && Size == size;
}
