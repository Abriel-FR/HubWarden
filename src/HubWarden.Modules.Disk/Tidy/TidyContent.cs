using HubWarden.Core.Documents;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>What the text of a document says about it.</summary>
/// <param name="Words">The words that decided, from our own lists: never a piece of the document itself.</param>
/// <param name="Party">Supplier, bank or organisation.</param>
/// <param name="Date">Date of the document, null if none was found.</param>
public sealed record TidyContent(TidyKind Kind, IReadOnlyList<string> Words, string? Party, DateTime? Date);

/// <summary>Result of reading one file, valid as long as the file does not change.</summary>
/// <param name="Content">Null when the text was read but says too little, or was not read.</param>
public sealed record TidyReading(DateTime ChangedUtc, long Size, DocumentStatus Status, TidyContent? Content);
