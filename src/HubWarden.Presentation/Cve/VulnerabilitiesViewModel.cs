using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using HubWarden.Core.Elevation;
using HubWarden.Core.Logging;
using HubWarden.Core.Restore;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Cve;

/// <summary>"Vulnerabilities" tab: installed programs, later matched against published CVEs (locally).</summary>
public enum VulnerabilityFilter
{
    All,
    Vulnerable,
    Exploited,
    ToCheck,
}

public sealed class VulnerabilitiesViewModel : ObservableObject
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<InstalledSoftware>>> _listSoftware;
    private readonly Func<IProgress<(double Percent, string Status)>, CancellationToken, Task<SyncResult>> _updateDatabase;
    private readonly Func<IReadOnlyList<InstalledSoftware>, CancellationToken, Task<(SyncResult Database, IReadOnlyList<SoftwareMatch> Matches)>> _analyze;
    private readonly Func<string, CancellationToken, Task<ElevationResult>>? _createRestorePoint;
    private readonly Func<string, CancellationToken, Task<UpdateOutcome>>? _upgrade;
    private readonly Func<string, CancellationToken, Task<UpdateOutcome?>>? _checkUpgrade;

    /// <summary>Programs (name and version) winget has nothing for, this session: the button stays off.</summary>
    private readonly HashSet<string> _nothingToUpdate = new(StringComparer.OrdinalIgnoreCase);
    private readonly DismissedFlaws _dismissed;
    private IReadOnlyList<InstalledSoftware> _software = [];
    private IReadOnlyList<SoftwareMatch> _matches = [];
    private DateTimeOffset? _databaseDate;
    private VulnerabilityFilter _filter;
    private string _updateMessage = string.Empty;
    private SoftwareRowViewModel? _manualUpdateRow;
    private bool _updateSucceeded;
    private readonly List<SoftwareRowViewModel> _all = [];
    private string _databaseText = T("Vulnerability database not downloaded yet.");
    private string _updateError = string.Empty;
    private double _progress;
    private string _searchText = string.Empty;
    private SoftwareRowViewModel? _selectedRow;
    private string _summary = T("Reading installed software...");
    private string _error = string.Empty;
    private bool _isBusy;
    private bool _isLoaded;

    public VulnerabilitiesViewModel(CveModule module, IRestorePointService restorePoints)
        : this(
            CveModule.ListSoftwareAsync,
            (progress, ct) => module!.UpdateDatabaseAsync(progress, ct),
            CveModule.AnalyzeAsync,
            (description, ct) => restorePoints!.CreateAsync(description, ct),
            WingetUpdater.UpgradeAsync,
            DismissedFlaws.Load(DismissedFlaws.DefaultPath),
            WingetUpdater.CheckAsync)
    {
        ArgumentNullException.ThrowIfNull(module);
        Title = module.Title;
    }

    public VulnerabilitiesViewModel(
        Func<CancellationToken, Task<IReadOnlyList<InstalledSoftware>>> listSoftware,
        Func<IProgress<(double Percent, string Status)>, CancellationToken, Task<SyncResult>> updateDatabase,
        Func<IReadOnlyList<InstalledSoftware>, CancellationToken, Task<(SyncResult Database, IReadOnlyList<SoftwareMatch> Matches)>> analyze,
        Func<string, CancellationToken, Task<ElevationResult>>? createRestorePoint = null,
        Func<string, CancellationToken, Task<UpdateOutcome>>? upgrade = null,
        DismissedFlaws? dismissed = null,
        Func<string, CancellationToken, Task<UpdateOutcome?>>? checkUpgrade = null)
    {
        _checkUpgrade = checkUpgrade;
        _dismissed = dismissed ?? DismissedFlaws.InMemory();
        DismissSelectedCommand = new RelayCommand(DismissSelected, () => SelectedRow is { IsVulnerable: true });
        RestoreSelectedCommand = new RelayCommand(RestoreSelected, () => SelectedRow is { HasDismissed: true });
        _createRestorePoint = createRestorePoint;
        _upgrade = upgrade;
        UpdateSelectedCommand = new AsyncRelayCommand(UpdateSelectedAsync, () => IsIdle && SelectedRow is { CanUpdate: true } row && !_nothingToUpdate.Contains(UpdateKey(row)));
        _listSoftware = listSoftware;
        _updateDatabase = updateDatabase;
        _analyze = analyze;
        FilterCommand = new RelayCommand<string>(f =>
        {
            if (Enum.TryParse<VulnerabilityFilter>(f, out var filter))
            {
                // The KPI cards are the filters: clicking the active one goes back to "All".
                Filter = filter == Filter ? VulnerabilityFilter.All : filter;
            }
        });
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => IsIdle);
    }

    /// <summary>
    /// Downloads the public vulnerability data (whole feeds, nothing about this PC is sent), then compares locally.
    /// Only on the user's click.
    /// </summary>
    public IAsyncRelayCommand CheckCommand { get; }

    /// <summary>Restore point, then "winget upgrade" for the program in the detail panel (C-04).</summary>
    public IAsyncRelayCommand UpdateSelectedCommand { get; }

    /// <summary>"Not relevant for me": hides the selected program's current flaws, on this PC only.</summary>
    public IRelayCommand DismissSelectedCommand { get; }

    /// <summary>Shows the flaws the user dismissed for the selected program again.</summary>
    public IRelayCommand RestoreSelectedCommand { get; }

    /// <summary>Asked before updating, with the program's name; set by the view. No answer = nothing done.</summary>
    public Func<string, Task<bool>>? ConfirmUpdateAsync { get; set; }

    /// <summary>
    /// Called after each comparison, and when the user dismisses or restores flaws, so the home page shows the same
    /// result: database date (null = not downloaded), matches and dismissed flaws. Wired by the window.
    /// </summary>
    public Action<DateTimeOffset?, IReadOnlyList<SoftwareMatch>, DismissedFlaws>? Compared { get; set; }

    public string UpdateMessage
    {
        get => _updateMessage;
        private set
        {
            if (SetProperty(ref _updateMessage, value))
            {
                OnPropertyChanged(nameof(HasUpdateMessage));
            }
        }
    }

    public bool HasUpdateMessage => UpdateMessage.Length > 0;

    /// <summary>The program winget could not update: the message then offers its publisher's website. Null otherwise.</summary>
    public SoftwareRowViewModel? ManualUpdateRow
    {
        get => _manualUpdateRow;
        private set
        {
            if (SetProperty(ref _manualUpdateRow, value))
            {
                OnPropertyChanged(nameof(HasManualUpdateLink));
            }
        }
    }

    public bool HasManualUpdateLink => ManualUpdateRow is { HasPublisherUrl: true };

    public bool UpdateSucceeded
    {
        get => _updateSucceeded;
        private set => SetProperty(ref _updateSucceeded, value);
    }

    /// <summary>Size and date of the local vulnerability database.</summary>
    public string DatabaseText
    {
        get => _databaseText;
        private set => SetProperty(ref _databaseText, value);
    }

    /// <summary>Why the database could not be updated; the previous one stays in use.</summary>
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

    /// <summary>Download progress, 0 to 100.</summary>
    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public bool IsIdle => !IsBusy;

    public string Title { get; } = T("Vulnerabilities");

    /// <summary>Lines shown with the current search.</summary>
    public ObservableCollection<SoftwareRowViewModel> Rows { get; } = [];

    /// <summary>Reads the installed programs on this PC only (no network). Runs when the tab opens.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    public int SoftwareCount => _all.Count;

    /// <summary>Sure matches only (well-known programs).</summary>
    public int VulnerableCount => _all.Count(r => r.IsConfirmed);

    /// <summary>Name-based guesses, shown apart so they never raise a false alarm.</summary>
    public int ToCheckCount => _all.Count(r => r.NeedsCheck);

    public bool HasToCheck => ToCheckCount > 0;

    public int ExploitedCount => _all.Count(r => r.IsKnownExploited);

    /// <summary>The red "exploited" card only shows when there is one.</summary>
    public bool HasExploited => ExploitedCount > 0;

    /// <summary>Once the database is there, the "actively exploited" card stays, even at 0: proof that none was found.</summary>
    public bool ShowsExploitedCard => !NeedsDatabase;

    /// <summary>Takes a <see cref="VulnerabilityFilter"/> name.</summary>
    public IRelayCommand<string> FilterCommand { get; }

    public VulnerabilityFilter Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>The database was never downloaded: invite the user to run a check.</summary>
    public bool NeedsDatabase { get; private set; } = true;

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
                CheckCommand.NotifyCanExecuteChanged();
                UpdateSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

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

    public SoftwareRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(HasNoSelection));
                UpdateSelectedCommand.NotifyCanExecuteChanged();
                DismissSelectedCommand.NotifyCanExecuteChanged();
                RestoreSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasSelection => SelectedRow is not null;

    public bool HasNoSelection => SelectedRow is null;

    public bool IsEmpty => IsLoaded && Rows.Count == 0;

    public Task EnsureLoadedAsync() => IsLoaded || IsBusy ? Task.CompletedTask : RefreshCommand.ExecuteAsync(null);

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        Error = string.Empty;
        try
        {
            Summary = T("Reading installed software...");
            using var timing = AppLog.Current.Time("cve", "read and compare");
            var software = await _listSoftware(cancellationToken).ConfigureAwait(true);
            Summary = T("Comparing with the vulnerability database...");
            var (database, matches) = await _analyze(software, cancellationToken).ConfigureAwait(true);
            timing.Details = string.Create(
                CultureInfo.InvariantCulture,
                $"programs={software.Count} vulnerable={matches.Count} exploited={matches.Count(m => m.IsKnownExploited)} high={matches.Count(m => m.Confidence == MatchConfidence.High)} database={database.CveCount}");
            _software = software;
            _matches = matches;
            IsLoaded = true;
            _databaseDate = database.UpdatedAt;
            NeedsDatabase = database.UpdatedAt is null;
            DatabaseText = Describe(database);
            OnPropertyChanged(nameof(NeedsDatabase));
            OnPropertyChanged(nameof(ShowsExploitedCard));
            BuildRows();
        }
        catch (OperationCanceledException)
        {
            Summary = T("Reading cancelled.");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException or System.Data.Common.DbException)
        {
            Error = e.Message;
            Summary = T("The installed software could not be read.");
            AppLog.Current.Error("cve", "read and compare failed", e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void DismissSelected()
    {
        if (SelectedRow is { Match: { } match } row)
        {
            Remember(() => _dismissed.Dismiss(row.Name, match.Cves.Select(c => c.Id)));
            AppLog.Current.Info("cve", string.Create(CultureInfo.InvariantCulture, $"dismissed flaws={match.Cves.Count}"));
            BuildRows();
        }
    }

    private void RestoreSelected()
    {
        if (SelectedRow is { } row)
        {
            Remember(() => _dismissed.Restore(row.Name));
            AppLog.Current.Info("cve", "dismissed flaws shown again");
            BuildRows();
        }
    }

    private void Remember(Action change)
    {
        try
        {
            change();
            Error = string.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Applied for this session anyway; only saving failed.
            Error = T("Your choice applies until HubWarden closes: it could not be saved. {0}", e.Message);
            AppLog.Current.Error("cve", "dismissed flaws not saved", e);
        }
    }

    /// <summary>Rows from the last comparison, without the flaws the user dismissed.</summary>
    private void BuildRows()
    {
        var selected = SelectedRow?.Software;
        var rows = new List<SoftwareRowViewModel>();
        var flagged = new HashSet<InstalledSoftware>();
        foreach (var match in _matches)
        {
            var kept = match.Cves.Where(c => !_dismissed.IsDismissed(match.Software.Name, c.Id)).ToList();
            var dismissed = match.Cves.Count - kept.Count;
            flagged.Add(match.Software);
            rows.Add(new SoftwareRowViewModel(match.Software, kept.Count > 0 ? match with { Cves = kept } : null, dismissed));
        }

        // Most urgent first (the matcher's order), then fully dismissed ones, then the other programs by name.
        _all.Clear();
        _all.AddRange(rows.Where(r => r.IsVulnerable));
        _all.AddRange(rows.Where(r => !r.IsVulnerable));
        _all.AddRange(_software.Where(s => !flagged.Contains(s)).Select(s => new SoftwareRowViewModel(s, isChecked: !NeedsDatabase)));
        OnPropertyChanged(nameof(SoftwareCount));
        OnPropertyChanged(nameof(VulnerableCount));
        OnPropertyChanged(nameof(ExploitedCount));
        OnPropertyChanged(nameof(ToCheckCount));
        OnPropertyChanged(nameof(HasToCheck));
        OnPropertyChanged(nameof(HasExploited));
        Summary = DescribeCounts();
        ApplyFilter();
        SelectedRow = _all.FirstOrDefault(r => r.Software == selected);
        Compared?.Invoke(_databaseDate, _matches, _dismissed);
    }


    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        UpdateError = string.Empty;
        try
        {
            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                Progress = p.Percent;
                Summary = p.Status;
            });
            SyncResult result;
            using (var timing = AppLog.Current.Time("cve", "database update"))
            {
                result = await _updateDatabase(progress, cancellationToken).ConfigureAwait(true);
                timing.Failed = result.Error is not null;
                timing.Details = string.Create(CultureInfo.InvariantCulture, $"cves={result.CveCount} exploited={result.KnownExploitedCount}{(result.Error is null ? string.Empty : " error=offline-or-server")}");
            }

            DatabaseText = Describe(result);
            if (result.Error is { } error)
            {
                UpdateError = result.UpdatedAt is null
                    ? error + " " + T("Check your connection and try again.")
                    : error + " " + T("The database from {0:g} is used.", result.UpdatedAt.Value.ToLocalTime());
            }

            // Compare again with the fresh data (local only).
            await RefreshAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            Summary = T("Check cancelled.");
        }
        finally
        {
            Progress = 0;
            IsBusy = false;
        }
    }

    private async Task UpdateSelectedAsync(CancellationToken cancellationToken)
    {
        if (SelectedRow is not { CanUpdate: true } row || _createRestorePoint is null || _upgrade is null)
        {
            return;
        }

        UpdateMessage = string.Empty;
        ManualUpdateRow = null;
        UpdateSucceeded = false;

        // Ask winget first (read-only): no confirmation, restore point or admin prompt when there is nothing to install.
        if (_checkUpgrade is not null)
        {
            IsBusy = true;
            Summary = T("Checking winget for a newer version of {0}...", row.Name);
            UpdateOutcome? nothing;
            try
            {
                using var timing = AppLog.Current.Time("cve", "winget check");
                nothing = await _checkUpgrade(row.Software.Name, cancellationToken).ConfigureAwait(true);
                timing.Details = $"outcome={nothing?.Kind.ToString() ?? "Available"}";
            }
            finally
            {
                IsBusy = false;
            }

            if (nothing is not null)
            {
                RememberNothingToUpdate(row, nothing);
                Summary = DescribeCounts();
                return;
            }

            Summary = DescribeCounts();
        }

        if (ConfirmUpdateAsync is null || !await ConfirmUpdateAsync(row.Name).ConfigureAwait(true))
        {
            return;
        }

        IsBusy = true;
        var updated = false;
        try
        {
            // Rule: a restore point before any change, and nothing if it fails.
            Summary = T("Creating a restore point...");
            var restore = await _createRestorePoint($"Update {row.Name}", cancellationToken).ConfigureAwait(true);
            if (!restore.Succeeded)
            {
                AppLog.Current.Warn("cve", $"winget update stopped: restore point {restore.Code}");
                UpdateMessage = T("No restore point, so nothing was changed. {0}", restore.Message ?? ElevationMessages.Describe(restore.Code));
                return;
            }

            Summary = T("Updating {0} with winget...", row.Name);
            UpdateOutcome outcome;
            using (var timing = AppLog.Current.Time("cve", "winget update"))
            {
                outcome = await _upgrade(row.Software.Name, cancellationToken).ConfigureAwait(true);
                timing.Failed = !outcome.Succeeded;
                timing.Details = $"outcome={outcome.Kind}";
            }

            UpdateSucceeded = outcome.Succeeded;
            UpdateMessage = $"{row.Name}: {outcome.Message}";
            updated = outcome.Succeeded;
            ManualUpdateRow = updated || outcome.Kind is UpdateOutcomeKind.Cancelled ? null : row;
            if (outcome.Kind is UpdateOutcomeKind.NoUpdate or UpdateOutcomeKind.NotInWinget or UpdateOutcomeKind.Ambiguous)
            {
                RememberNothingToUpdate(row, outcome);
            }
        }
        finally
        {
            IsBusy = false;
        }

        if (updated)
        {
            // Read the programs again and compare with the local database: the fixed program drops off.
            await RefreshAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            Summary = DescribeCounts();
        }
    }

    private static string UpdateKey(SoftwareRowViewModel row) => $"{row.Software.Name}\t{row.Software.Version}";

    private void RememberNothingToUpdate(SoftwareRowViewModel row, UpdateOutcome outcome)
    {
        _nothingToUpdate.Add(UpdateKey(row));
        UpdateSucceeded = false;
        UpdateMessage = $"{row.Name}: {outcome.Message}";
        ManualUpdateRow = row;
        UpdateSelectedCommand.NotifyCanExecuteChanged();
    }

    private string DescribeCounts()
    {
        if (NeedsDatabase)
        {
            return N(
                SoftwareCount,
                "{0} program installed. Check for vulnerabilities to compare it with the public lists of flaws.",
                "{0} programs installed. Check for vulnerabilities to compare them with the public lists of flaws.");
        }

        var programs = N(SoftwareCount, "{0} program checked", "{0} programs checked");
        var flaws = VulnerableCount == 0
            ? T("{0}: no known flaw.", programs)
            : N(VulnerableCount, "{1}: {0} has known flaws.", "{1}: {0} have known flaws.", programs);
        return ToCheckCount == 0
            ? flaws
            : flaws + " " + N(ToCheckCount, "{0} more may be affected: check it.", "{0} more may be affected: check them.");
    }

    public static string Describe(SyncResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.UpdatedAt is null)
        {
            return T("Vulnerability database not downloaded yet.");
        }

        return T(
            "Vulnerability database: {0:N0} flaws in applications, {1:N0} actively exploited. Updated {2:g}.",
            result.CveCount,
            result.KnownExploitedCount,
            result.UpdatedAt.Value.ToLocalTime());
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        var shown = _all.Where(r => Filter switch
        {
            VulnerabilityFilter.Vulnerable => r.IsConfirmed,
            VulnerabilityFilter.ToCheck => r.NeedsCheck,
            VulnerabilityFilter.Exploited => r.IsKnownExploited,
            _ => true,
        });
        foreach (var row in shown.Where(r => SearchText.Length == 0 || r.Matches(SearchText)))
        {
            Rows.Add(row);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }
}
