using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Disk.Cleanup;

/// <summary>One type of data the user can accept or refuse to clean.</summary>
/// <param name="Id">Stable identifier, used to remember the user's choice.</param>
/// <param name="Folders">The only folders this type may read or clean. Their content is cleaned, never the folders themselves.</param>
/// <param name="MinimumAge">Items changed more recently than this are kept.</param>
public sealed record CleanupCategory(
    string Id,
    string Group,
    string Title,
    string Description,
    IReadOnlyList<string> Folders,
    TimeSpan MinimumAge,
    bool SelectedByDefault);

/// <summary>
/// The closed list of what the clean-up may touch: folders of the signed-in user only, no admin rights.
/// Left out on purpose: browser profiles (they also hold passwords and cookies), Downloads, and Windows' own folders.
/// </summary>
public static class CleanupCatalog
{
    public const string WindowsGroup = "Windows";
    public static string GraphicsGroup => T("Graphics cache");

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public static IReadOnlyList<CleanupCategory> ForCurrentUser() => Create(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Fixed paths rather than the TEMP variable, which any program can point at another folder.
    /// Returns nothing if Windows does not give a full path.
    /// </summary>
    public static IReadOnlyList<CleanupCategory> Create(string localAppData, string userProfile)
    {
        if (!Path.IsPathFullyQualified(localAppData) || !Path.IsPathFullyQualified(userProfile))
        {
            return [];
        }

        string Local(params ReadOnlySpan<string> parts) => Path.Join(localAppData, Path.Join(parts));
        string LocalLow(params ReadOnlySpan<string> parts) => Path.Join(userProfile, "AppData", "LocalLow", Path.Join(parts));
        var rebuilt = T("Rebuilt automatically. Games may load slowly the first time.");

        return
        [
            new("temp", WindowsGroup, T("Temporary files"), T("Left behind by apps and installers, older than 7 days."), [Local("Temp")], Week, true),
            new("crash-dumps", WindowsGroup, T("App crash files"), T("Saved when an app stopped working, older than 7 days."), [Local("CrashDumps")], Week, true),
            new(
                "error-reports",
                WindowsGroup,
                T("Windows error reports"),
                T("Reports about apps that failed, older than 7 days."),
                [Local("Microsoft", "Windows", "WER", "ReportArchive"), Local("Microsoft", "Windows", "WER", "ReportQueue")],
                Week,
                true),
            new("directx-cache", GraphicsGroup, T("DirectX cache"), rebuilt, [Local("D3DSCache")], TimeSpan.Zero, false),
            new(
                "nvidia-cache",
                GraphicsGroup,
                T("NVIDIA cache"),
                rebuilt,
                [Local("NVIDIA", "DXCache"), Local("NVIDIA", "GLCache"), LocalLow("NVIDIA", "PerDriverVersion", "DXCache")],
                TimeSpan.Zero,
                false),
            new("amd-cache", GraphicsGroup, T("AMD cache"), rebuilt, [Local("AMD", "DxCache"), Local("AMD", "DxcCache"), Local("AMD", "VkCache"), Local("AMD", "GLCache")], TimeSpan.Zero, false),
            new("intel-cache", GraphicsGroup, T("Intel cache"), rebuilt, [LocalLow("Intel", "ShaderCache")], TimeSpan.Zero, false),
        ];
    }
}
