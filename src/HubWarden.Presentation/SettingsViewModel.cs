using System.Globalization;
using System.Reflection;
using HubWarden.Core.Elevation;
using HubWarden.Core.Logging;
using HubWarden.Core.Network;
using HubWarden.Core.Restore;
using HubWarden.Core.Settings;
using HubWarden.Modules.Cve.Data;
using HubWarden.Modules.Registry;
using HubWarden.Presentation.Cve;
using HubWarden.Presentation.Languages;
using HubWarden.Presentation.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation;

public enum MessageKind
{
    None,
    Success,
    Warning,
    Error,
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly IRestorePointService _restorePoints;
    private readonly AppUpdateService? _updates;
    private readonly AppSettingsStore _settings;
    private readonly VulnerabilitiesViewModel? _vulnerabilities;
    private readonly string _databasePath;
    private string _databaseText = T("Reading...");
    private string _backupsText = T("Reading...");
    private bool _hasDatabase;
    private string _message = string.Empty;
    private MessageKind _messageKind;
    private AvailableUpdate? _update;
    private string? _installerPath;
    private string _updateStatus = T("Not checked yet. HubWarden only looks for a new version when you ask.");
    private MessageKind _updateKind;
    private double _downloadProgress;
    private bool _isUpdateBusy;

    public SettingsViewModel(IRestorePointService restorePoints, AppUpdateService? updates = null, AppSettingsStore? settings = null, VulnerabilitiesViewModel? vulnerabilities = null, string? databasePath = null)
    {
        _vulnerabilities = vulnerabilities;
        _databasePath = databasePath ?? VulnerabilityStore.DefaultPath;
        UpdateDatabaseCommand = new AsyncRelayCommand(UpdateDatabaseAsync, () => _vulnerabilities is { IsBusy: false });
        ResetDatabaseCommand = new AsyncRelayCommand(ResetDatabaseAsync, () => HasDatabase && _vulnerabilities is not { IsBusy: true });
        if (_vulnerabilities is not null)
        {
            _vulnerabilities.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(VulnerabilitiesViewModel.IsBusy))
                {
                    UpdateDatabaseCommand.NotifyCanExecuteChanged();
                    ResetDatabaseCommand.NotifyCanExecuteChanged();
                }
                else if (e.PropertyName == nameof(VulnerabilitiesViewModel.Summary) && _vulnerabilities.IsBusy)
                {
                    DatabaseText = _vulnerabilities.Summary;
                }
            };
        }

        _restorePoints = restorePoints;
        _updates = updates;
        _settings = settings ?? new AppSettingsStore(AppSettingsStore.DefaultPath);
        _settings.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(ThemeIndex));
            OnPropertyChanged(nameof(LanguageIndex));
            OnPropertyChanged(nameof(LanguageHint));
            OnPropertyChanged(nameof(OfflineMode));
        };
        ResetSettingsCommand = new RelayCommand(ResetSettings);
        CreateRestorePointCommand = new AsyncRelayCommand(CreateRestorePointAsync);
        CheckUpdateCommand = new AsyncRelayCommand(CheckUpdateAsync, () => _updates is not null && !IsUpdateBusy);
        DownloadUpdateCommand = new AsyncRelayCommand(DownloadUpdateAsync, () => Update is not null && _installerPath is null && !IsUpdateBusy);
        RunInstallerCommand = new AsyncRelayCommand(RunInstallerAsync, () => _installerPath is not null && !IsUpdateBusy);
    }

    // ---- Appearance and reset (ST-01) ----

    /// <summary>Theme choice for the segmented control: 0 System, 1 Light, 2 Dark.</summary>
    public int ThemeIndex
    {
        get => (int)_settings.Current.Theme;
        set
        {
            if (value is < 0 or > 2 || value == (int)_settings.Current.Theme)
            {
                return;
            }

            var theme = (AppTheme)value;
            if (!_settings.Update(s => s with { Theme = theme }))
            {
                ShowMessage(T("The setting applies now but could not be saved for next time."), MessageKind.Warning);
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Language choice: 0 Windows language, 1 English, 2 French.</summary>
    public int LanguageIndex
    {
        get => (int)_settings.Current.Language;
        set
        {
            if (value is < 0 or > 2 || value == (int)_settings.Current.Language)
            {
                return;
            }

            var language = (AppLanguage)value;
            if (!_settings.Update(s => s with { Language = language }))
            {
                ShowMessage(T("The setting applies now but could not be saved for next time."), MessageKind.Warning);
            }
        }
    }

    /// <summary>Texts are read once, when the app opens: says so after a change that would show another language.</summary>
    public string LanguageHint => AppLanguages.Resolve(_settings.Current.Language, CultureInfo.CurrentUICulture) == Language
        ? T("Follow Windows or choose a language. Applied the next time HubWarden starts.")
        : T("Close HubWarden and open it again to change the language.");

    // ---- Privacy and network (ST-02) ----

    /// <summary>When on, HubWarden downloads nothing (security lists, new version). Scans keep working on the last data.</summary>
    public bool OfflineMode
    {
        get => _settings.Current.OfflineMode;
        set
        {
            if (value == _settings.Current.OfflineMode)
            {
                return;
            }

            if (!_settings.Update(s => s with { OfflineMode = value }))
            {
                ShowMessage(T("The setting applies now but could not be saved for next time."), MessageKind.Warning);
            }

            AppLog.Current.Info("settings", value ? "offline mode on" : "offline mode off");
            OnPropertyChanged();
        }
    }

    /// <summary>The only sites HubWarden contacts itself; the same list is enforced on every download.</summary>
    public static IReadOnlyList<AllowedDomain> Domains => NetworkPolicy.Domains;

    /// <summary>Local log of every download (site, path, result). Never sent anywhere.</summary>
    public static string DownloadLogPath => Path.Join(AppLog.DefaultFolder, "downloads.log");

    // ---- Security databases and backups (ST-03) ----

    /// <summary>Downloads the latest public lists, like "Check" on the Vulnerabilities tab.</summary>
    public IAsyncRelayCommand UpdateDatabaseCommand { get; }

    /// <summary>Deletes the local database; the next check downloads it again.</summary>
    public IAsyncRelayCommand ResetDatabaseCommand { get; }

    public string DatabaseText
    {
        get => _databaseText;
        private set => SetProperty(ref _databaseText, value);
    }

    public bool HasDatabase
    {
        get => _hasDatabase;
        private set
        {
            if (SetProperty(ref _hasDatabase, value))
            {
                ResetDatabaseCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string BackupsText
    {
        get => _backupsText;
        private set => SetProperty(ref _backupsText, value);
    }

    public static string BackupsFolder => RegistryBackups.Folder;

    /// <summary>Reads the database and backup sizes (local files only). Called when the page opens.</summary>
    public async Task RefreshStorageAsync()
    {
        var path = _databasePath;
        var (database, backups) = await Task.Run(() => (ReadDatabase(path), ReadBackups())).ConfigureAwait(true);
        HasDatabase = database is not null;
        DatabaseText = DescribeDatabase(database);
        BackupsText = backups;
    }

    public static string DescribeDatabase(DatabaseInfo? info) => info is null
        ? T("Not downloaded yet. Use Update now, or Check on the Vulnerabilities tab.")
        : info.UpdatedAt is { } at
            ? T("{0:N0} flaws, {1:N0} actively exploited. {2} on disk, updated {3:g}.", info.CveCount, info.KnownExploitedCount, FormatSize(info.Bytes), at.ToLocalTime())
            : T("{0:N0} flaws, {1:N0} actively exploited. {2} on disk.", info.CveCount, info.KnownExploitedCount, FormatSize(info.Bytes));

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => T("{0:0.0} GB", bytes / (double)(1L << 30)),
        >= 1L << 20 => T("{0:0} MB", bytes / (double)(1L << 20)),
        >= 1L << 10 => T("{0:0} KB", bytes / (double)(1L << 10)),
        _ => T("{0} bytes", bytes),
    };

    private static DatabaseInfo? ReadDatabase(string path)
    {
        try
        {
            return VulnerabilityDatabase.Read(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            return null;
        }
    }

    private static string ReadBackups()
    {
        try
        {
            var list = RegistryBackups.List();
            if (list.Count == 0)
            {
                return T("No backup yet. One is made before every registry clean-up.");
            }

            var bytes = list.Sum(b => File.Exists(b.Path) ? new FileInfo(b.Path).Length : 0);
            return N(
                list.Count,
                "{0} backup, {1}. Made before every registry clean-up; restore them from the Registry tab.",
                "{0} backups, {1}. Made before every registry clean-up; restore them from the Registry tab.",
                FormatSize(bytes));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return T("The backup folder could not be read.");
        }
    }

    private async Task UpdateDatabaseAsync()
    {
        if (_vulnerabilities is null)
        {
            return;
        }

        await _vulnerabilities.CheckCommand.ExecuteAsync(null).ConfigureAwait(true);
        await RefreshStorageAsync().ConfigureAwait(true);
        if (_vulnerabilities.HasUpdateError)
        {
            ShowMessage(_vulnerabilities.UpdateError, MessageKind.Warning);
        }
    }

    private async Task ResetDatabaseAsync()
    {
        try
        {
            VulnerabilityDatabase.Delete(_databasePath);
            AppLog.Current.Info("settings", "vulnerability database deleted");
            ShowMessage(T("The vulnerability database was deleted. Use Update now to download it again."), MessageKind.Success);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowMessage(T("The database is in use. Wait for the current check to finish, then try again."), MessageKind.Warning);
        }

        await RefreshStorageAsync().ConfigureAwait(true);
        if (_vulnerabilities is not null)
        {
            await _vulnerabilities.RefreshCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    /// <summary>Back to default settings. Scans, backups and logs are kept.</summary>
    public IRelayCommand ResetSettingsCommand { get; }

    /// <summary>Where the local log files are (never sent anywhere).</summary>
    public static string LogsFolder => AppLog.DefaultFolder;

    public static Uri ProjectPage => new($"https://github.com/{AppUpdate.Repository}");

    public static Uri ReleaseNotesPage => new($"https://github.com/{AppUpdate.Repository}/releases");

    private void ResetSettings()
    {
        var saved = _settings.Reset();
        AppLog.Current.Info("settings", "reset to defaults");
        ShowMessage(
            saved ? T("Settings are back to their defaults. Your scans, backups and logs are kept.") : T("Settings are back to their defaults for now, but the settings file could not be deleted."),
            saved ? MessageKind.Success : MessageKind.Warning);
    }

    private void ShowMessage(string message, MessageKind kind)
    {
        MessageKind = MessageKind.None;
        Message = message;
        MessageKind = kind;
    }

    // ---- S-07: new HubWarden version ----

    /// <summary>Looks for a newer release on GitHub (public data only).</summary>
    public IAsyncRelayCommand CheckUpdateCommand { get; }

    /// <summary>Downloads the installer and checks its SHA-256 against the digest GitHub published.</summary>
    public IAsyncRelayCommand DownloadUpdateCommand { get; }

    /// <summary>Checks the downloaded installer once more, then starts it (Windows asks for admin rights).</summary>
    public IAsyncRelayCommand RunInstallerCommand { get; }

    /// <summary>Starts the verified installer; set by the view. Returns false if it could not start.</summary>
    public Func<string, bool>? LaunchInstaller { get; set; }

    /// <summary>Raised when a check finds a newer version (the window shows a badge on Settings).</summary>
    public event EventHandler? UpdateFound;

    public AvailableUpdate? Update
    {
        get => _update;
        private set
        {
            if (SetProperty(ref _update, value))
            {
                OnPropertyChanged(nameof(HasUpdate));
                OnPropertyChanged(nameof(ReleasePage));
                DownloadUpdateCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasUpdate => Update is not null;

    public Uri ReleasePage => Update?.Page ?? new Uri($"https://github.com/{AppUpdate.Repository}/releases");

    public bool IsInstallerReady => _installerPath is not null;

    public string UpdateStatus
    {
        get => _updateStatus;
        private set => SetProperty(ref _updateStatus, value);
    }

    public MessageKind UpdateKind
    {
        get => _updateKind;
        private set => SetProperty(ref _updateKind, value);
    }

    public double DownloadProgress
    {
        get => _downloadProgress;
        private set => SetProperty(ref _downloadProgress, value);
    }

    public bool IsUpdateBusy
    {
        get => _isUpdateBusy;
        private set
        {
            if (SetProperty(ref _isUpdateBusy, value))
            {
                CheckUpdateCommand.NotifyCanExecuteChanged();
                DownloadUpdateCommand.NotifyCanExecuteChanged();
                RunInstallerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private async Task CheckUpdateAsync(CancellationToken cancellationToken)
    {
        if (_updates is null)
        {
            return;
        }

        IsUpdateBusy = true;
        try
        {
            var update = await _updates.CheckAsync(AppUpdate.ParseVersion(Version), cancellationToken).ConfigureAwait(true);
            if (update is not null && update.Version != Update?.Version)
            {
                _installerPath = null;
                OnPropertyChanged(nameof(IsInstallerReady));
            }

            Update = update;
            UpdateKind = update is null ? MessageKind.Success : MessageKind.Warning;
            UpdateStatus = update is null
                ? T("HubWarden {0} is the latest version.", Version)
                : update.IsPreview
                    ? T("HubWarden {0} (preview) is available. You have {1}.", update.Version, Version)
                    : T("HubWarden {0} is available. You have {1}.", update.Version, Version);
            AppLog.Current.Info("update", update is null ? "check: up to date" : string.Create(CultureInfo.InvariantCulture, $"check: {update.Version} available"));
            if (update is not null)
            {
                UpdateFound?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OfflineModeException ex)
        {
            UpdateKind = MessageKind.Warning;
            UpdateStatus = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            AppLog.Current.Info("update", "check failed: " + ex.GetType().Name);
            UpdateKind = MessageKind.Error;
            UpdateStatus = T("Could not reach GitHub. Check your connection and try again.");
        }
        finally
        {
            IsUpdateBusy = false;
        }
    }

    private async Task DownloadUpdateAsync(CancellationToken cancellationToken)
    {
        if (_updates is null || Update is not { } update)
        {
            return;
        }

        IsUpdateBusy = true;
        DownloadProgress = 0;
        try
        {
            UpdateKind = MessageKind.None;
            UpdateStatus = T("Downloading HubWarden {0}...", update.Version);
            _installerPath = await _updates.DownloadAsync(update, new Progress<double>(p => DownloadProgress = p * 100), cancellationToken).ConfigureAwait(true);
            UpdateKind = MessageKind.Success;
            UpdateStatus = T("HubWarden {0} is downloaded and matches the checksum published on GitHub. Ready to install.", update.Version);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _installerPath = null;
            UpdateKind = MessageKind.Error;
            UpdateStatus = ex is InvalidDataException or OfflineModeException ? ex.Message : T("The download failed. Try again later.");
            AppLog.Current.Info("update", "download failed: " + ex.GetType().Name);
        }
        finally
        {
            OnPropertyChanged(nameof(IsInstallerReady));
            IsUpdateBusy = false;
        }
    }

    private async Task RunInstallerAsync(CancellationToken cancellationToken)
    {
        if (_installerPath is not { } path || Update is not { } update || LaunchInstaller is null)
        {
            return;
        }

        IsUpdateBusy = true;
        try
        {
            if (!await AppUpdateService.IsIntactAsync(path, update.InstallerSha256, cancellationToken).ConfigureAwait(true))
            {
                File.Delete(path);
                _installerPath = null;
                UpdateKind = MessageKind.Error;
                UpdateStatus = T("The installer changed on disk since it was checked. It was deleted: download it again.");
                return;
            }

            // Audit: the installer will close HubWarden, so say it before it starts.
            AppLog.Current.Info("app", $"update installer {update.Version} launched");
            if (!LaunchInstaller(path))
            {
                UpdateKind = MessageKind.Warning;
                UpdateStatus = T("The installer did not start (administrator permission declined?).");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _installerPath = null;
            UpdateKind = MessageKind.Error;
            UpdateStatus = T("The downloaded installer could not be read. Download it again.");
        }
        finally
        {
            OnPropertyChanged(nameof(IsInstallerReady));
            IsUpdateBusy = false;
        }
    }

    public static string Version =>
        typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    public IAsyncRelayCommand CreateRestorePointCommand { get; }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public MessageKind MessageKind
    {
        get => _messageKind;
        private set => SetProperty(ref _messageKind, value);
    }

    private async Task CreateRestorePointAsync(CancellationToken cancellationToken)
    {
        MessageKind = MessageKind.None;
        var result = await _restorePoints.CreateAsync("Manual restore point", cancellationToken);
        Message = result.Succeeded
            ? T("Restore point created. Windows keeps at most one automatic point per 24 hours, so a recent one may have been reused.")
            : result.Message ?? ElevationMessages.Describe(result.Code);
        MessageKind = result.Code switch
        {
            ElevationExitCode.Success => MessageKind.Success,
            ElevationExitCode.UserCancelled or ElevationExitCode.RestoreDisabled => MessageKind.Warning,
            _ => MessageKind.Error,
        };
    }
}
