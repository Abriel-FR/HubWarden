using System.Runtime.InteropServices;

namespace HubWarden.Platform;

/// <summary>Folders of the signed-in user that .NET does not list.</summary>
public static partial class KnownFolders
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The Downloads folder, even when the user moved it. Null if Windows does not answer.</summary>
    public static string? Downloads()
    {
        var result = SHGetKnownFolderPath(DownloadsId, 0, 0, out var text);
        try
        {
            return result == 0 ? Marshal.PtrToStringUni(text) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
}
