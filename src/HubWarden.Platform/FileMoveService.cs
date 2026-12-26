using System.Runtime.InteropServices;
using HubWarden.Core.Files;

namespace HubWarden.Platform;

public sealed partial class FileMoveService : IFileMoveService
{
    private const int AccessDenied = 5;
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int FileExists = 80;
    private const int AlreadyExists = 183;

    public FileMoveOutcome Move(string path, string newPath)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(newPath))
        {
            return FileMoveOutcome.Failed;
        }

        // No flag: File.Move would allow a copy to another drive, which can stop halfway.
        if (MoveFileEx(path, newPath, 0))
        {
            return FileMoveOutcome.Moved;
        }

        return Marshal.GetLastPInvokeError() switch
        {
            FileExists or AlreadyExists => FileMoveOutcome.NameTaken,
            SharingViolation or LockViolation => FileMoveOutcome.InUse,
            AccessDenied => FileMoveOutcome.AccessDenied,
            _ => FileMoveOutcome.Failed,
        };
    }

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string from, string to, uint flags);
}
