using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Drivers;

/// <summary>
/// Driver updates through the Windows Update Agent built into Windows. HubWarden sends nothing itself:
/// Windows asks Microsoft's update service, as it does in Settings > Windows Update.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class WindowsUpdateClient
{
    public const string DriverCriteria = "IsInstalled=0 and Type='Driver' and IsHidden=0";

    private static readonly Guid UpdateSessionClassId = new("4CB43D7F-7EEE-4906-8698-60DA1C38F2FE");
    private static readonly Guid UpdateCollectionClassId = new("13639463-00DB-4646-803D-528026140D88");

    // OperationResultCode (wuapi.h).
    private const int ResultSucceeded = 2;
    private const int ResultSucceededWithErrors = 3;

    /// <summary>Asks Windows Update which driver updates apply to this PC. Can take a minute or two.</summary>
    public static Task<IReadOnlyList<DriverOffer>> SearchDriversAsync() => RunInMultithreadedApartment(SearchDrivers);

    private static IReadOnlyList<DriverOffer> SearchDrivers()
    {
        using var session = ComDispatch.Create(UpdateSessionClassId);
        using var searcher = session.Object("CreateUpdateSearcher");
        using var result = searcher.Object("Search", DriverCriteria);
        using var updates = result.Object("Updates");
        var count = updates.Int("Count");
        var offers = new List<DriverOffer>(count);
        for (var i = 0; i < count; i++)
        {
            using var update = updates.Object("Item", i);
            using var identity = update.Object("Identity");
            var date = update.Date("DriverVerDate");
            offers.Add(new DriverOffer(
                UpdateId: identity.String("UpdateID"),
                Title: update.String("Title"),
                HardwareId: update.String("DriverHardwareID"),
                Provider: update.String("DriverProvider"),
                Model: update.String("DriverModel"),
                Date: date is { } d ? DateOnly.FromDateTime(d) : null));
        }

        return offers;
    }

    /// <summary>
    /// Downloads and installs the given driver updates through Windows Update. Needs administrator
    /// rights: only called by the elevated helper, after it created a restore point. The updates are
    /// searched again here, so only what Windows Update itself offers can be installed.
    /// </summary>
    public static Task<DriverInstallOutcome> InstallDriversAsync(IReadOnlyCollection<string> updateIds) =>
        RunInMultithreadedApartment(() => InstallDrivers(updateIds));

    private static DriverInstallOutcome InstallDrivers(IReadOnlyCollection<string> updateIds)
    {
        var wanted = new HashSet<string>(updateIds, StringComparer.OrdinalIgnoreCase);
        using var session = ComDispatch.Create(UpdateSessionClassId);
        using var searcher = session.Object("CreateUpdateSearcher");
        using var result = searcher.Object("Search", DriverCriteria);
        using var updates = result.Object("Updates");
        using var selection = ComDispatch.Create(UpdateCollectionClassId);
        var count = updates.Int("Count");
        var picked = 0;
        for (var i = 0; i < count; i++)
        {
            using var update = updates.Object("Item", i);
            using var identity = update.Object("Identity");
            if (!wanted.Contains(identity.String("UpdateID")))
            {
                continue;
            }

            if (!update.Bool("EulaAccepted"))
            {
                update.Call("AcceptEula");
            }

            selection.Call("Add", update);
            picked++;
        }

        if (picked == 0)
        {
            return DriverInstallOutcome.NothingToInstall;
        }

        using var downloader = session.Object("CreateUpdateDownloader");
        downloader.Put("Updates", selection);
        downloader.Call("Download");

        using var installer = session.Object("CreateUpdateInstaller");
        installer.Put("Updates", selection);
        using var installation = installer.Object("Install");
        var code = installation.Int("ResultCode");
        var reboot = installation.Bool("RebootRequired");
        return code switch
        {
            ResultSucceeded when picked < wanted.Count => DriverInstallOutcome.PartlyInstalled,
            ResultSucceeded => reboot ? DriverInstallOutcome.InstalledRebootRequired : DriverInstallOutcome.Installed,
            ResultSucceededWithErrors => DriverInstallOutcome.PartlyInstalled,
            _ => DriverInstallOutcome.Failed,
        };
    }

    /// <summary>Plain-English text for the Windows Update errors users actually meet.</summary>
    public static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.HResult switch
        {
            unchecked((int)0x8024402C) or unchecked((int)0x80072EE7) or unchecked((int)0x80072EFD) or unchecked((int)0x80072EE2) or unchecked((int)0x8024401B)
                => T("Windows Update could not be reached. Check the internet connection, then try again."),
            unchecked((int)0x8024001E) => T("Windows is shutting down or restarting the update service. Try again in a minute."),
            unchecked((int)0x80240032) => T("Internal error: the search request was rejected by Windows Update."),
            unchecked((int)0x80070422) => T("The Windows Update service is turned off on this PC."),
            _ => T("Windows Update did not answer (code 0x{0:X8}).", error.HResult),
        };
    }

    // WUA objects need a COM apartment; a dedicated MTA thread keeps the UI thread free.
    internal static Task<T> RunInMultithreadedApartment<T>(Func<T> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var hr = CoInitializeEx(0, 0 /* COINIT_MULTITHREADED */);
            try
            {
                completion.SetResult(work());
            }
#pragma warning disable CA1031 // Handed to the awaiting caller.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                completion.SetException(ex);
            }
            finally
            {
                if (hr >= 0)
                {
                    CoUninitialize();
                }
            }
        })
        {
            IsBackground = true,
            Name = "HubWarden Windows Update",
        };
        thread.Start();
        return completion.Task;
    }

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoInitializeEx(nint reserved, uint flags);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void CoUninitialize();
}
