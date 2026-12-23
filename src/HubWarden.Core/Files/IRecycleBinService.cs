namespace HubWarden.Core.Files;

/// <summary>Recycle Bin of the signed-in user, for many items at once (no window per item).</summary>
public interface IRecycleBinService
{
    /// <summary>
    /// Moves a file or folder to the Recycle Bin without any window. An item in use is left in place (Failed).
    /// Only when an item cannot go to the Recycle Bin does Windows ask; a refusal there returns Cancelled.
    /// </summary>
    RecycleOutcome Move(string path);
}
