namespace HubWarden.Core.Files;

public enum FileMoveOutcome
{
    Moved,

    /// <summary>Something already has the new name: nothing was replaced.</summary>
    NameTaken,

    /// <summary>Open in another program.</summary>
    InUse,

    /// <summary>Refused by Windows or by an antivirus that protects the folder.</summary>
    AccessDenied,
    Failed,
}

/// <summary>Moves one file inside a drive, in the user's session (no admin rights).</summary>
public interface IFileMoveService
{
    /// <summary>A simple rename: never replaces a file, and never copies to another drive. The folder must exist.</summary>
    FileMoveOutcome Move(string path, string newPath);
}
