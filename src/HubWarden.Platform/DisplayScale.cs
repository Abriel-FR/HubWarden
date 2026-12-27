using System.Runtime.InteropServices;

namespace HubWarden.Platform;

/// <summary>Display scale of a window (1 at 100 %, 1.5 at 150 %), known before its content is loaded.</summary>
public static partial class DisplayScale
{
    public static double Of(nint window)
    {
        var dpi = GetDpiForWindow(window);
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetDpiForWindow(nint hwnd);
}
