namespace HubWarden.Core.Files;

public enum RecycleOutcome
{
    Recycled,
    Cancelled,
    NotFound,
    NoRecycleBin,
    Failed,
}

public sealed record RecycleResult(RecycleOutcome Outcome, string Message);

/// <summary>File actions done in the user's session (no admin rights): show in Explorer, send to the Recycle Bin.</summary>
public interface IShellFileService
{
    /// <summary>Opens File Explorer with the item selected.</summary>
    void Reveal(string path);

    /// <summary>Opens a document with the program Windows uses for it. Other types of file are refused.</summary>
    void OpenDocument(string path);

    /// <summary>
    /// Moves a file or folder to the Recycle Bin. Never deletes permanently on its own:
    /// drives without a Recycle Bin are refused, and Windows asks before any permanent deletion.
    /// </summary>
    RecycleResult MoveToRecycleBin(string path);
}
