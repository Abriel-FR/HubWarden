using System.Diagnostics;
using HubWarden.Core.Documents;
using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using Microsoft.VisualBasic.FileIO;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Platform;

public sealed class ShellFileService : IShellFileService
{
    public void Reveal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid path.", nameof(path));
        }

        // Full path to explorer.exe: never resolved from PATH or the current folder.
        var explorer = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var process = Process.Start(new ProcessStartInfo(explorer, $"/select,\"{path}\"") { UseShellExecute = false });
    }

    public void OpenDocument(string path)
    {
        // Same types as the document reader: never a program or a script.
        if (!Path.IsPathFullyQualified(path) || DocumentFormats.Of(path) is null)
        {
            throw new ArgumentException("Not a document.", nameof(path));
        }

        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public RecycleResult MoveToRecycleBin(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path))
        {
            return new RecycleResult(RecycleOutcome.NotFound, T("This item no longer exists."));
        }

        // Removable and network drives have no Recycle Bin: Windows would delete for good.
        if (Path.GetPathRoot(Path.GetFullPath(path)) is not { Length: > 0 } root || new DriveInfo(root).DriveType != DriveType.Fixed)
        {
            return new RecycleResult(RecycleOutcome.NoRecycleBin, T("This drive has no Recycle Bin, so nothing is deleted here."));
        }

        // Audit: the line is on disk before Windows starts moving anything (no path: it is personal data).
        using var timing = AppLog.Current.Time("disk", isFolder ? "move folder to recycle bin" : "move file to recycle bin");
        try
        {
            // AllDialogs: Windows shows progress and asks before deleting for good
            // (e.g. item too large for the Recycle Bin). Cancelling there is not an error.
            if (isFolder)
            {
                FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
            }
            else
            {
                FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            timing.Failed = true;
            return new RecycleResult(RecycleOutcome.Failed, ex.Message);
        }

        var moved = !Directory.Exists(path) && !File.Exists(path);
        timing.Details = moved ? "outcome=Recycled" : "outcome=Cancelled";
        return moved
            ? new RecycleResult(RecycleOutcome.Recycled, T("Moved to the Recycle Bin."))
            : new RecycleResult(RecycleOutcome.Cancelled, T("Nothing was moved."));
    }
}
