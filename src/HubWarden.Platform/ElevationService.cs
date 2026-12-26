using System.ComponentModel;
using System.Diagnostics;
using HubWarden.Core.Elevation;
using HubWarden.Core.Logging;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Platform;

/// <summary>
/// Starts HubWarden.Elevated.exe through UAC for one allow-listed command and
/// returns its exit code. The UI itself always runs without admin rights.
/// </summary>
public sealed class ElevationService : IElevationService
{
    public const string HelperFileName = "HubWarden.Elevated.exe";
    private const int ErrorCancelled = 1223;

    private readonly string _helperPath;

    public ElevationService()
        : this(Path.Join(AppContext.BaseDirectory, HelperFileName))
    {
    }

    // The helper is only ever looked up next to the app, which the installer puts
    // in Program Files (writable by administrators only). Never from PATH or the
    // current directory.
    internal ElevationService(string helperPath) => _helperPath = helperPath;

    public async Task<ElevationResult> RunAsync(ElevatedCommand command, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (!File.Exists(_helperPath))
        {
            return new ElevationResult(ElevationExitCode.HelperMissing, T("{0} was not found next to the application.", HelperFileName));
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _helperPath,
            Arguments = HelperArguments.Build(command, arguments),
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(_helperPath)!,
        };

        // Audit: "admin <command> started" is on disk before the helper runs (command name only, no arguments).
        using var timing = AppLog.Current.Time("admin", command.ToString());
        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                timing.Failed = true;
                return new ElevationResult(ElevationExitCode.OperationFailed, T("The helper did not start."));
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var code = (ElevationExitCode)process.ExitCode;
            timing.Failed = code != ElevationExitCode.Success;
            timing.Details = $"exit={code}";
            return new ElevationResult(code, ElevationMessages.Describe(code));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            timing.Details = "exit=UserCancelled";
            return new ElevationResult(ElevationExitCode.UserCancelled, ElevationMessages.Describe(ElevationExitCode.UserCancelled));
        }
    }
}
