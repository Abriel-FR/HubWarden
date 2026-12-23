using System.Runtime.InteropServices;
using HubWarden.Core.Files;

namespace HubWarden.Platform;

public sealed partial class RecycleBinService : IRecycleBinService
{
    private const uint Delete = 0x0003;
    private const ushort Silent = 0x0004;
    private const ushort NoConfirmation = 0x0010;
    private const ushort AllowUndo = 0x0040; // Recycle Bin instead of a permanent deletion.
    private const ushort NoErrorUi = 0x0400;
    private const ushort WarnBeforePermanentDeletion = 0x4000; // Wins over NoConfirmation when an item cannot be recycled.

    public RecycleOutcome Move(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Wildcards would match other files, and a relative path depends on the current folder.
        if (!Path.IsPathFullyQualified(path) || path.AsSpan().ContainsAny('*', '?', '\0'))
        {
            return RecycleOutcome.Failed;
        }

        // Removable and network drives have no Recycle Bin: Windows would delete for good.
        if (Path.GetPathRoot(path) is not { Length: > 0 } root || new DriveInfo(root).DriveType != DriveType.Fixed)
        {
            return RecycleOutcome.NoRecycleBin;
        }

        if (!Path.Exists(path))
        {
            return RecycleOutcome.NotFound;
        }

        // The function takes a list of paths that ends with an empty one.
        var from = Marshal.StringToHGlobalUni(path + "\0");
        try
        {
            var operation = new FileOperation
            {
                Function = Delete,
                From = from,
                Flags = AllowUndo | Silent | NoConfirmation | NoErrorUi | WarnBeforePermanentDeletion,
            };
            var error = SHFileOperation(ref operation);
            if (operation.Aborted != 0)
            {
                return RecycleOutcome.Cancelled;
            }

            return error == 0 && !Path.Exists(path) ? RecycleOutcome.Recycled : RecycleOutcome.Failed;
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref FileOperation operation);

    // SHFILEOPSTRUCTW, 64-bit layout (the app ships for x64 and ARM64 only).
    [StructLayout(LayoutKind.Sequential)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        public nint From;
        public nint To;
        public ushort Flags;
        public int Aborted;
        public nint NameMappings;
        public nint ProgressTitle;
    }
}
