namespace HubWarden.Core.Files;

/// <summary>What the Recycle Bin holds, all drives together.</summary>
public sealed record RecycleBinContent(long Size, long Items);

/// <summary>Recycle Bin of the signed-in user, for many items at once (no window per item).</summary>
public interface IRecycleBinService
{
    /// <summary>
    /// Moves a file or folder to the Recycle Bin without any window. An item in use is left in place (Failed).
    /// Only when an item cannot go to the Recycle Bin does Windows ask; a refusal there returns Cancelled.
    /// </summary>
    RecycleOutcome Move(string path);

    /// <summary>Null if Windows does not answer.</summary>
    RecycleBinContent? Read();

    /// <summary>Deletes for good everything in the Recycle Bin, without asking: the caller must have asked. False if Windows refused.</summary>
    bool Empty();

    /// <summary>Opens the Recycle Bin in File Explorer.</summary>
    void Open();
}
