using System.Globalization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Elevation;
using HubWarden.Core.Logging;
using HubWarden.Modules.Drivers;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Drivers;

public enum InstallResultKind
{
    None,
    Success,
    Warning,
    Error,
}

public enum DriverFilter
{
    All,
    UpToDate,
    Updates,
    Old,
    Problems,
    System,
}

/// <summary>"Drivers" tab: lists devices and their drivers, with filters, search and a detail panel.</summary>
public sealed class DriversViewModel : ObservableObject
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<InstalledDriver>>> _listDrivers;
    private readonly Func<CancellationToken, Task<IReadOnlyList<DriverOffer>>> _searchUpdates;
    private readonly Func<Exception, string> _describeUpdateError;
    private DateTimeOffset? _readAt;
    private DateTimeOffset? _checkedAt;
    private string _updateError = string.Empty;
    private bool _isCheckingUpdates;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<ElevationResult>>? _install;
    private readonly Func<string, CancellationToken, Task<ElevationResult>>? _rollback;
    private bool _isInstalling;
    private string _installMessage = string.Empty;
    private InstallResultKind _installResult;
    private readonly TimeProvider _clock;
    private readonly List<DriverRowViewModel> _all = [];
    private DriverFilter _filter = DriverFilter.All;
    private string _searchText = string.Empty;
    private DriverRowViewModel? _selectedRow;
    private string _summary = T("Reading drivers...");
    private string _error = string.Empty;
    private bool _isBusy;
    private bool _isLoaded;

    /// <summary>Called after each reading, so the home page shows the same counts. Wired by the window.</summary>
    public Action<IReadOnlyList<InstalledDriver>>? DriversRead { get; set; }

    public DriversViewModel(DriversModule module, TimeProvider clock, IElevationService elevation)
        : this(
            DriversModule.ListDriversAsync,
            DriversModule.SearchUpdatesAsync,
            DriversModule.DescribeUpdateError,
            clock,
            (ids, ct) => elevation.RunAsync(ElevatedCommand.InstallDriverUpdates, DriverUpdateArguments.Pack(ids), ct),
            (id, ct) => elevation.RunAsync(ElevatedCommand.RollbackDriver, DriverRollbackArguments.Pack(id), ct))
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(elevation);
        Title = module.Title;
    }

    public DriversViewModel(
        Func<CancellationToken, Task<IReadOnlyList<InstalledDriver>>> listDrivers,
        Func<CancellationToken, Task<IReadOnlyList<DriverOffer>>> searchUpdates,
        Func<Exception, string> describeUpdateError,
        TimeProvider clock,
        Func<IReadOnlyList<string>, CancellationToken, Task<ElevationResult>>? install = null,
        Func<string, CancellationToken, Task<ElevationResult>>? rollback = null)
    {
        _install = install;
        _rollback = rollback;
        RollbackSelectedCommand = new AsyncRelayCommand(RollbackSelectedAsync, () => IsIdle && CanRollBack(SelectedRow));
        InstallCommand = new AsyncRelayCommand(() => InstallAsync(_all.Where(r => r.IsChecked).ToList()), () => IsIdle && CheckedCount > 0);
        InstallSelectedCommand = new AsyncRelayCommand(
            () => InstallAsync(SelectedRow is { HasOffer: true } row ? [row] : []),
            () => IsIdle && SelectedRow is { HasOffer: true });
        _listDrivers = listDrivers;
        _searchUpdates = searchUpdates;
        _describeUpdateError = describeUpdateError;
        _clock = clock;
        RefreshCommand = new AsyncRelayCommand(ct => RefreshAsync(checkUpdates: false, ct));
        CheckUpdatesCommand = new AsyncRelayCommand(ct => RefreshAsync(checkUpdates: true, ct), () => IsIdle);
        FilterCommand = new RelayCommand<string>(f =>
        {
            if (Enum.TryParse<DriverFilter>(f, out var filter))
            {
                // The KPI cards are the filters: clicking the active one goes back to "All".
                Filter = filter == Filter ? DriverFilter.All : filter;
            }
        });
    }

    public string Title { get; } = T("Drivers");

    /// <summary>Lines shown with the current filter and search.</summary>
    public ObservableCollection<DriverRowViewModel> Rows { get; } = [];

    /// <summary>Reads the drivers on this PC only (no network). Runs when the tab opens.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Reads the drivers again, then lets Windows ask Windows Update. Only on the user's click.</summary>
    public IAsyncRelayCommand CheckUpdatesCommand { get; }

    /// <summary>Installs every ticked update (one UAC prompt, restore point first).</summary>
    public IAsyncRelayCommand InstallCommand { get; }

    /// <summary>Installs the update of the line shown in the detail panel.</summary>
    public IAsyncRelayCommand InstallSelectedCommand { get; }

    /// <summary>
    /// P-05: puts back the previous driver Windows kept for the selected device (one UAC prompt, restore point first).
    /// Offered for drivers that did not come with Windows.
    /// </summary>
    public IAsyncRelayCommand RollbackSelectedCommand { get; }

    /// <summary>Asked before a rollback, with the device name; set by the view. No answer = nothing changed.</summary>
    public Func<string, Task<bool>>? ConfirmRollbackAsync { get; set; }

    /// <summary>Asked before installing, with the number of updates; set by the view. No answer = nothing installed.</summary>
    public Func<int, Task<bool>>? ConfirmInstallAsync { get; set; }

    public bool IsInstalling
    {
        get => _isInstalling;
        private set => SetProperty(ref _isInstalling, value);
    }

    public string InstallMessage
    {
        get => _installMessage;
        private set => SetProperty(ref _installMessage, value);
    }

    public InstallResultKind InstallResult
    {
        get => _installResult;
        private set
        {
            if (SetProperty(ref _installResult, value))
            {
                OnPropertyChanged(nameof(HasInstallResult));
            }
        }
    }

    public bool HasInstallResult => InstallResult != InstallResultKind.None;

    public int CheckedCount => _all.Count(r => r.IsChecked);

    public string InstallLabel => N(CheckedCount, "Install {0} update", "Install {0} updates");

    public bool HasUpdates => UpdateCount > 0;

    /// <summary>Takes a <see cref="DriverFilter"/> name.</summary>
    public IRelayCommand<string> FilterCommand { get; }

    public bool IsLoaded
    {
        get => _isLoaded;
        private set => SetProperty(ref _isLoaded, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                CheckUpdatesCommand.NotifyCanExecuteChanged();
                InstallCommand.NotifyCanExecuteChanged();
                InstallSelectedCommand.NotifyCanExecuteChanged();
                RollbackSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => Error.Length > 0;

    /// <summary>Why Windows Update could not be checked; the local list stays usable.</summary>
    public string UpdateError
    {
        get => _updateError;
        private set
        {
            if (SetProperty(ref _updateError, value))
            {
                OnPropertyChanged(nameof(HasUpdateError));
            }
        }
    }

    public bool HasUpdateError => UpdateError.Length > 0;

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        private set => SetProperty(ref _isCheckingUpdates, value);
    }

    public DriverFilter Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value))
            {
                OnPropertyChanged(nameof(IsAllFilter));
                OnPropertyChanged(nameof(IsUpToDateFilter));
                OnPropertyChanged(nameof(IsUpdatesFilter));
                OnPropertyChanged(nameof(IsOldFilter));
                OnPropertyChanged(nameof(IsProblemsFilter));
                OnPropertyChanged(nameof(IsSystemFilter));
                OnPropertyChanged(nameof(IsSystemNoteVisible));
                ApplyFilter();
            }
        }
    }

    public bool IsAllFilter => Filter == DriverFilter.All;

    public bool IsUpToDateFilter => Filter == DriverFilter.UpToDate;

    public bool IsUpdatesFilter => Filter == DriverFilter.Updates;

    public bool IsOldFilter => Filter == DriverFilter.Old;

    public bool IsProblemsFilter => Filter == DriverFilter.Problems;

    public bool IsSystemFilter => Filter == DriverFilter.System;

    /// <summary>Explains why Windows' own drivers are folded away.</summary>
    public bool IsSystemNoteVisible => IsSystemFilter;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    public DriverRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(HasNoSelection));
                OnPropertyChanged(nameof(CanRollBackSelected));
                InstallSelectedCommand.NotifyCanExecuteChanged();
                RollbackSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasSelection => SelectedRow is not null;

    public bool HasNoSelection => SelectedRow is null;

    /// <summary>Shows the "Roll back driver" button in the detail panel.</summary>
    public bool CanRollBackSelected => _rollback is not null && CanRollBack(SelectedRow);

    private static bool CanRollBack(DriverRowViewModel? row) =>
        row is not null && !row.Driver.IsInbox && DriverRollbackArguments.IsValid(row.Driver.InstanceId);

    // Counters: "your" drivers exclude the ones shipped inside Windows.
    public int DriverCount => Mine.Count();

    public int UpToDateCount => Mine.Count(r => r.Status == DriverStatus.UpToDate);

    public int UpdateCount => Mine.Count(r => r.Status == DriverStatus.UpdateAvailable);

    public int OldCount => Mine.Count(r => r.Status == DriverStatus.Old);

    public int ProblemCount => _all.Count(r => r.Status == DriverStatus.Problem);

    public int SystemCount => _all.Count(r => r.Driver.IsSystem);

    /// <summary>The red "Problems" card only shows when a device is in trouble.</summary>
    public bool HasProblems => ProblemCount > 0;

    public bool IsEmpty => IsLoaded && Rows.Count == 0;

    private IEnumerable<DriverRowViewModel> Mine => _all.Where(r => !r.Driver.IsSystem);

    /// <summary>First local read when the tab opens. Windows Update is only asked on the user's click.</summary>
    public Task EnsureLoadedAsync() => IsLoaded || IsBusy ? Task.CompletedTask : RefreshCommand.ExecuteAsync(null);

    private async Task RefreshAsync(bool checkUpdates, CancellationToken cancellationToken)
    {
        IsBusy = true;
        Error = string.Empty;
        UpdateError = string.Empty;
        try
        {
            Summary = T("Reading drivers...");
            IReadOnlyList<InstalledDriver> drivers;
            using (var timing = AppLog.Current.Time("drivers", "read"))
            {
                drivers = await _listDrivers(cancellationToken).ConfigureAwait(true);
                timing.Details = string.Create(CultureInfo.InvariantCulture, $"devices={drivers.Count}");
            }

            var previousOffers = _all.Where(r => r.Offer is not null).ToDictionary(r => r.Driver.InstanceId, r => r.Offer!, StringComparer.OrdinalIgnoreCase);
            var selectedId = SelectedRow?.Driver.InstanceId;
            foreach (var old in _all)
            {
                old.PropertyChanged -= OnRowChanged;
            }

            _all.Clear();
            _all.AddRange(drivers
                .Select(d => new DriverRowViewModel(d, DateOnly.FromDateTime(_clock.GetLocalNow().Date)))
                .OrderByDescending(r => r.Status == DriverStatus.Problem)
                .ThenBy(r => r.Driver.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));
            _readAt = _clock.GetLocalNow();
            foreach (var row in _all)
            {
                row.PropertyChanged += OnRowChanged;
            }

            // A plain re-read keeps what Windows Update said last time, if the driver did not change since.
            var kept = _all
                .Select(r => (Row: r, Offer: previousOffers.GetValueOrDefault(r.Driver.InstanceId)))
                .Where(p => p.Offer is not null && DriverOfferMatcher.IsNewer(p.Offer, p.Row.Driver));
            foreach (var (row, offer) in kept)
            {
                row.Offer = offer;
            }

            IsLoaded = true;
            Refreshed(selectedId);
            DriversRead?.Invoke(drivers);

            if (checkUpdates)
            {
                await CheckUpdatesAsync(cancellationToken).ConfigureAwait(true);
                Refreshed(selectedId);
            }
        }
        catch (OperationCanceledException)
        {
            Summary = T("Cancelled.");
        }
#pragma warning disable CA1031 // Shown to the user instead of crashing the app.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Error = ex.Message;
            Summary = T("The drivers could not be read.");
            AppLog.Current.Error("drivers", "read failed", ex);
        }
        finally
        {
            IsBusy = false;
            IsCheckingUpdates = false;
        }
    }

    // Windows Update is asked by Windows itself; a failure there keeps the local list usable.
    private async Task CheckUpdatesAsync(CancellationToken cancellationToken)
    {
        IsCheckingUpdates = true;
        Summary = T("{0} drivers · checking Windows Update (this can take a minute)...", DriverCount);
        using var timing = AppLog.Current.Time("drivers", "windows update check");
        try
        {
            var offers = await _searchUpdates(cancellationToken).ConfigureAwait(true);
            var matches = DriverOfferMatcher.Match(_all.Select(r => r.Driver), offers);
            timing.Details = string.Create(CultureInfo.InvariantCulture, $"offers={offers.Count} matched={matches.Count}");
            foreach (var row in _all)
            {
                row.Offer = matches.GetValueOrDefault(row.Driver.InstanceId);
            }

            _checkedAt = _clock.GetLocalNow();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // Shown to the user; the inventory stays on screen.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            UpdateError = _describeUpdateError(ex);
            timing.Failed = true;
            AppLog.Current.Error("drivers", "windows update check failed", ex);
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private async Task InstallAsync(IReadOnlyList<DriverRowViewModel> rows)
    {
        var ids = rows.Select(r => r.Offer!.UpdateId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (_install is null || ids.Count == 0)
        {
            return;
        }

        if (ids.Count > DriverUpdateArguments.MaxUpdates)
        {
            ShowResult(InstallResultKind.Warning, T("Select at most {0} updates at a time.", DriverUpdateArguments.MaxUpdates));
            return;
        }

        if (ConfirmInstallAsync is null || !await ConfirmInstallAsync(ids.Count).ConfigureAwait(true))
        {
            return;
        }

        IsBusy = true;
        IsInstalling = true;
        InstallResult = InstallResultKind.None;
        Summary = T("Creating a restore point, then installing from Windows Update (this can take several minutes)...");
        ElevationResult result;
        try
        {
            result = await _install(ids, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            IsInstalling = false;
            IsBusy = false;
        }

        var (kind, text) = result.Code switch
        {
            ElevationExitCode.Success => (InstallResultKind.Success, ids.Count == 1 ? T("The update is installed.") : T("{0} updates are installed.", ids.Count)),
            ElevationExitCode.RebootRequired or ElevationExitCode.PartiallyInstalled or ElevationExitCode.NothingToInstall or ElevationExitCode.UserCancelled
                => (InstallResultKind.Warning, ElevationMessages.Describe(result.Code)),
            ElevationExitCode.RestoreDisabled
                => (InstallResultKind.Error, ElevationMessages.Describe(result.Code) + " " + T("Nothing was installed.")),
            _ => (InstallResultKind.Error, ElevationMessages.Describe(result.Code)),
        };
        ShowResult(kind, text);
        AppLog.Current.Info("drivers", string.Create(CultureInfo.InvariantCulture, $"install updates={ids.Count} result={result.Code}"));

        // Re-read locally: installed drivers now show their new version and lose their offer.
        await RefreshAsync(checkUpdates: false, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task RollbackSelectedAsync()
    {
        if (_rollback is null || SelectedRow is not { } row || !CanRollBack(row))
        {
            return;
        }

        if (ConfirmRollbackAsync is null || !await ConfirmRollbackAsync(row.Driver.DeviceName).ConfigureAwait(true))
        {
            return;
        }

        IsBusy = true;
        IsInstalling = true;
        InstallResult = InstallResultKind.None;
        Summary = T("Creating a restore point, then putting back the previous driver...");
        ElevationResult result;
        try
        {
            result = await _rollback(row.Driver.InstanceId, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            IsInstalling = false;
            IsBusy = false;
        }

        var (kind, text) = result.Code switch
        {
            ElevationExitCode.Success => (InstallResultKind.Success, T("The previous driver of {0} is back.", row.Driver.DeviceName)),
            ElevationExitCode.RebootRequired => (InstallResultKind.Warning, T("The previous driver of {0} is back. Restart the PC to finish.", row.Driver.DeviceName)),
            ElevationExitCode.NoPreviousDriver or ElevationExitCode.UserCancelled => (InstallResultKind.Warning, ElevationMessages.Describe(result.Code)),
            ElevationExitCode.RestoreDisabled => (InstallResultKind.Error, ElevationMessages.Describe(result.Code) + " " + T("Nothing was changed.")),
            _ => (InstallResultKind.Error, ElevationMessages.Describe(result.Code)),
        };
        ShowResult(kind, text);
        AppLog.Current.Info("drivers", string.Create(CultureInfo.InvariantCulture, $"rollback result={result.Code}"));

        // Re-read locally: the line now shows the version that is back.
        await RefreshAsync(checkUpdates: false, CancellationToken.None).ConfigureAwait(true);
    }

    private void ShowResult(InstallResultKind kind, string message)
    {
        InstallMessage = message;
        InstallResult = kind;
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DriverRowViewModel.IsChecked))
        {
            OnPropertyChanged(nameof(CheckedCount));
            OnPropertyChanged(nameof(InstallLabel));
            InstallCommand.NotifyCanExecuteChanged();
        }
    }

    private void Refreshed(string? selectedId)
    {
        Summary = BuildSummary();
        OnCountsChanged();
        InstallCommand.NotifyCanExecuteChanged();
        InstallSelectedCommand.NotifyCanExecuteChanged();
        ApplyFilter();
        SelectedRow = Rows.FirstOrDefault(r => r.Driver.InstanceId == selectedId) ?? Rows.FirstOrDefault();
    }

    private string BuildSummary()
    {
        return _checkedAt is { } at
            ? T("{0} drivers · checked with Windows Update at {1:HH:mm} · HubWarden sends nothing about your PC", DriverCount, at)
            : T("{0} drivers · read at {1:HH:mm} · click Check for updates to ask Windows Update · HubWarden sends nothing about your PC", DriverCount, _readAt);
    }

    private void ApplyFilter()
    {
        var search = SearchText.Trim();
        var visible = _all.Where(r => Filter switch
        {
            DriverFilter.UpToDate => !r.Driver.IsSystem && r.Status == DriverStatus.UpToDate,
            DriverFilter.Updates => r.Status == DriverStatus.UpdateAvailable,
            DriverFilter.Old => r.Status == DriverStatus.Old,
            DriverFilter.Problems => r.Status == DriverStatus.Problem,
            DriverFilter.System => r.Driver.IsSystem,
            _ => !r.Driver.IsSystem,
        }).Where(r => r.Matches(search));

        Rows.Clear();
        foreach (var row in visible)
        {
            Rows.Add(row);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    private void OnCountsChanged()
    {
        foreach (var name in new[]
        {
            nameof(DriverCount), nameof(UpToDateCount), nameof(UpdateCount), nameof(OldCount), nameof(ProblemCount), nameof(SystemCount),
            nameof(CheckedCount), nameof(InstallLabel), nameof(HasUpdates), nameof(HasProblems),
        })
        {
            OnPropertyChanged(name);
        }
    }

}
