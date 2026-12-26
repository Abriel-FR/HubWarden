using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Elevation;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Modules.Registry;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Registry;

public enum FixResultKind
{
    None,
    Success,
    Warning,
    Error,
}

public enum RegistryFilter
{
    All,
    SafeToRemove,
    ToCheck,
    Hijackable,
}

/// <summary>"Registry" tab: read-only analysis of orphan references and unusual startup hooks.</summary>
public sealed class RegistryViewModel : ObservableObject
{
    private readonly Func<IProgress<ScanProgress>?, CancellationToken, Task<IReadOnlyList<RegistryIssue>>> _analyze;
    private readonly TimeProvider _clock;
    private readonly List<RegistryRowViewModel> _all = [];
    private RegistryFilter _filter = RegistryFilter.All;
    private string _searchText = string.Empty;
    private RegistryRowViewModel? _selectedRow;
    private string _summary = T("Not analysed yet.");
    private string _error = string.Empty;
    private bool _isBusy;
    private bool _isLoaded;
    private DateTimeOffset? _analysedAt;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<ElevationResult>>? _fix;
    private string _fixMessage = string.Empty;
    private FixResultKind _fixResult;
    private readonly Func<IReadOnlyList<RegistryBackup>> _listBackups;
    private readonly Func<string, CancellationToken, Task<ElevationResult>>? _restore;

    public RegistryViewModel(RegistryModule module, TimeProvider clock, IElevationService elevation)
        : this(
            RegistryModule.AnalyzeAsync,
            clock,
            (ids, ct) => elevation.RunAsync(ElevatedCommand.CleanRegistry, RegistryFixArguments.Pack(ids), ct),
            RegistryBackups.List,
            (id, ct) => elevation.RunAsync(ElevatedCommand.RestoreRegistryBackup, [id], ct))
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(elevation);
        Title = module.Title;
        Description = module.Description;
    }

    public RegistryViewModel(
        Func<IProgress<ScanProgress>?, CancellationToken, Task<IReadOnlyList<RegistryIssue>>> analyze,
        TimeProvider clock,
        Func<IReadOnlyList<string>, CancellationToken, Task<ElevationResult>>? fix = null,
        Func<IReadOnlyList<RegistryBackup>>? listBackups = null,
        Func<string, CancellationToken, Task<ElevationResult>>? restore = null)
    {
        _listBackups = listBackups ?? (() => []);
        _restore = restore;
        RestoreCommand = new AsyncRelayCommand<RegistryBackup>((b, ct) => RestoreAsync(b, ct), _ => !IsBusy);
        _analyze = analyze;
        _clock = clock;
        _fix = fix;
        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync, () => !IsBusy);
        FixCommand = new AsyncRelayCommand(ct => FixAsync(_all.Where(r => r.IsChecked).ToList(), ct), () => !IsBusy && CheckedCount > 0);
        FixSelectedCommand = new AsyncRelayCommand(
            ct => FixAsync(SelectedRow is { } row ? [row] : [], ct),
            () => !IsBusy && SelectedRow is not null);
        FilterCommand = new RelayCommand<string>(f =>
        {
            if (Enum.TryParse<RegistryFilter>(f, out var filter))
            {
                // The KPI cards are the filters: clicking the active one goes back to "All".
                Filter = filter == Filter ? RegistryFilter.All : filter;
            }
        });
    }

    public string Title { get; } = T("Registry");

    public string Description { get; } = T("Security hygiene · orphan references in startup, services, drivers, COM and shell extensions");

    public ObservableCollection<RegistryRowViewModel> Rows { get; } = [];

    /// <summary>Reads the registry again (read-only, no admin rights, no network).</summary>
    public IAsyncRelayCommand AnalyzeCommand { get; }

    /// <summary>Called after each analysis, so the home page shows the same counts. Wired by the window.</summary>
    public Action<IReadOnlyList<RegistryIssue>>? Analysed { get; set; }

    public IRelayCommand<string> FilterCommand { get; }

    /// <summary>Removes every ticked entry: one UAC prompt, restore point, backup, then removal.</summary>
    public IAsyncRelayCommand FixCommand { get; }

    /// <summary>Removes the entry shown in the detail panel.</summary>
    public IAsyncRelayCommand FixSelectedCommand { get; }

    /// <summary>Asked before removing (count, how many are "To check"); set by the view. No answer = nothing changed.</summary>
    public Func<int, int, Task<bool>>? ConfirmFixAsync { get; set; }

    /// <summary>Puts back one backup (one UAC prompt, restore point first).</summary>
    public IAsyncRelayCommand<RegistryBackup> RestoreCommand { get; }

    /// <summary>Asked before restoring; set by the view.</summary>
    public Func<RegistryBackup, Task<bool>>? ConfirmRestoreAsync { get; set; }

    /// <summary>Backups made before each clean-up, newest first.</summary>
    public ObservableCollection<RegistryBackup> Backups { get; } = [];

    public bool HasBackups => Backups.Count > 0;

    /// <summary>Reads the backups folder (no admin rights needed).</summary>
    public void LoadBackups()
    {
        Backups.Clear();
        try
        {
            foreach (var backup in _listBackups())
            {
                Backups.Add(backup);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Current.Warn("registry", $"Backups could not be listed: {e.Message}");
        }

        OnPropertyChanged(nameof(HasBackups));
    }

    public int CheckedCount => _all.Count(r => r.IsChecked);

    public bool HasChecked => CheckedCount > 0;

    public string FixLabel => N(CheckedCount, "Remove {0} entry", "Remove {0} entries");

    public string FixMessage
    {
        get => _fixMessage;
        private set => SetProperty(ref _fixMessage, value);
    }

    public FixResultKind FixResult
    {
        get => _fixResult;
        private set
        {
            if (SetProperty(ref _fixResult, value))
            {
                OnPropertyChanged(nameof(HasFixResult));
            }
        }
    }

    public bool HasFixResult => FixResult != FixResultKind.None;

    public RegistryFilter Filter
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

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value?.Trim() ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    public RegistryRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(HasNoSelection));
                FixSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasSelection => SelectedRow is not null;

    public bool HasNoSelection => SelectedRow is null;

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

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                AnalyzeCommand.NotifyCanExecuteChanged();
                FixCommand.NotifyCanExecuteChanged();
                FixSelectedCommand.NotifyCanExecuteChanged();
                RestoreCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public DateTimeOffset? AnalysedAt => _analysedAt;

    public int IssueCount => _all.Count;

    public int SafeCount => _all.Count(r => r.Issue.Risk == RegistryRisk.SafeToRemove);

    public int ToCheckCount => _all.Count(r => r.Issue.Risk == RegistryRisk.ToCheck);

    public int HijackableCount => _all.Count(r => r.IsHijackable);

    /// <summary>The "could be hijacked" card only shows when there is something in it.</summary>
    public bool HasHijackable => HijackableCount > 0;

    public bool IsEmpty => !IsBusy && Rows.Count == 0;

    /// <summary>Shown when the analysis found nothing at all.</summary>
    public bool IsClean => _isLoaded && !IsBusy && !HasError && _all.Count == 0;

    public string EmptyText => IsClean
        ? T("Nothing to clean: no entry points to a missing file and no unusual startup hook was found.")
        : T("No entry matches this filter.");

    public async Task EnsureLoadedAsync()
    {
        if (!_isLoaded && !IsBusy)
        {
            await AnalyzeCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        Error = string.Empty;
        Summary = T("Analysing the registry...");
        var progress = new Progress<ScanProgress>(p =>
        {
            // A late progress message must not overwrite the final summary.
            if (IsBusy)
            {
                Summary = p.Status;
            }
        });
        try
        {
            var issues = await _analyze(progress, cancellationToken).ConfigureAwait(true);
            foreach (var row in _all)
            {
                row.CheckedChanged -= OnRowChecked;
            }

            _all.Clear();
            _all.AddRange(issues
                .OrderBy(i => i.Category == RegistryCategory.Persistence ? 0 : i.InUserWritableFolder ? 1 : 2)
                .ThenBy(i => i.Category)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(i => new RegistryRowViewModel(i)));
            foreach (var row in _all)
            {
                row.CheckedChanged += OnRowChecked;
            }

            _analysedAt = _clock.GetUtcNow();
            _isLoaded = true;
            Analysed?.Invoke(issues);
            AppLog.Current.Info("registry", $"Analysis: {SafeCount} safe to remove, {ToCheckCount} to check.");
        }
        catch (OperationCanceledException)
        {
            Summary = T("Analysis cancelled.");
            return;
        }
#pragma warning disable CA1031 // Any read error is shown to the user instead of crashing the app.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Error = e.Message;
            AppLog.Current.Error("registry", "Analysis failed.", e);
        }
        finally
        {
            IsBusy = false;
        }

        Summary = BuildSummary();
        ApplyFilter();
        OnPropertyChanged(nameof(IssueCount));
        OnPropertyChanged(nameof(SafeCount));
        OnPropertyChanged(nameof(ToCheckCount));
        OnPropertyChanged(nameof(HijackableCount));
        OnPropertyChanged(nameof(HasHijackable));
        OnPropertyChanged(nameof(AnalysedAt));
        OnRowChecked(this, EventArgs.Empty);
    }

    private async Task RestoreAsync(RegistryBackup? backup, CancellationToken cancellationToken)
    {
        if (backup is null || _restore is null || ConfirmRestoreAsync is null || !await ConfirmRestoreAsync(backup).ConfigureAwait(true))
        {
            return;
        }

        FixResult = FixResultKind.None;
        IsBusy = true;
        Summary = T("Waiting for administrator permission...");
        ElevationResult result;
        try
        {
            result = await _restore(backup.Id, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        AppLog.Current.Info("registry", $"Restore of backup {backup.Id}: {result.Code}.");
        (FixResult, FixMessage) = result.Code switch
        {
            ElevationExitCode.Success => (FixResultKind.Success, T("The entries of this backup were put back. A restore point was made first.")),
            ElevationExitCode.NothingToInstall => (FixResultKind.Warning,
                T("This backup cannot be used: it is missing or was not written by HubWarden. Nothing was changed.")),
            ElevationExitCode.UserCancelled => (FixResultKind.Warning, T("Administrator permission was declined. Nothing was changed.")),
            _ => (FixResultKind.Error, ElevationMessages.Describe(result.Code)),
        };

        if (result.Code == ElevationExitCode.Success)
        {
            await AnalyzeAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            Summary = BuildSummary();
        }
    }

    private void OnRowChecked(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(FixLabel));
        FixCommand.NotifyCanExecuteChanged();
    }

    private async Task FixAsync(List<RegistryRowViewModel> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0 || _fix is null)
        {
            return;
        }

        if (rows.Count > RegistryFixArguments.MaxFixes)
        {
            FixResult = FixResultKind.Warning;
            FixMessage = T("At most {0} entries can be removed at once. Untick some and try again.", RegistryFixArguments.MaxFixes);
            return;
        }

        var toCheck = rows.Count(r => r.Issue.Risk == RegistryRisk.ToCheck);
        if (ConfirmFixAsync is null || !await ConfirmFixAsync(rows.Count, toCheck).ConfigureAwait(true))
        {
            return;
        }

        FixResult = FixResultKind.None;
        IsBusy = true;
        Summary = T("Waiting for administrator permission...");
        ElevationResult result;
        try
        {
            result = await _fix(rows.Select(r => r.Issue.FixId).ToList(), cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        AppLog.Current.Info("registry", $"Clean-up of {rows.Count} entries: {result.Code}.");
        (FixResult, FixMessage) = result.Code switch
        {
            ElevationExitCode.Success => (FixResultKind.Success,
                N(rows.Count, "{0} entry removed. A restore point and a backup were made first.", "{0} entries removed. A restore point and a backup were made first.")),
            ElevationExitCode.PartiallyInstalled => (FixResultKind.Warning,
                T("Some entries were removed, others could not be (in use, protected or already gone). A backup was made first.")),
            ElevationExitCode.NothingToInstall => (FixResultKind.Warning,
                T("These entries were already gone, nothing was changed.")),
            ElevationExitCode.UserCancelled => (FixResultKind.Warning, T("Administrator permission was declined. Nothing was changed.")),
            _ => (FixResultKind.Error, ElevationMessages.Describe(result.Code)),
        };

        if (result.Code != ElevationExitCode.UserCancelled)
        {
            await AnalyzeAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            Summary = BuildSummary();
        }
    }

    private string BuildSummary()
    {
        if (HasError)
        {
            return T("The registry could not be read.");
        }

        var when = _analysedAt?.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) ?? string.Empty;
        return _all.Count == 0
            ? T("Analysed at {0}: nothing to clean. Read-only, nothing was changed.", when)
            : N(_all.Count, "Analysed at {1}: {0} entry found. Read-only, nothing was changed.", "Analysed at {1}: {0} entries found. Read-only, nothing was changed.", when);
    }

    private void ApplyFilter()
    {
        var selected = SelectedRow;
        Rows.Clear();
        foreach (var row in _all.Where(r => Keep(r) && r.Matches(SearchText)))
        {
            Rows.Add(row);
        }

        SelectedRow = selected is not null && Rows.Contains(selected) ? selected : Rows.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsClean));
        OnPropertyChanged(nameof(EmptyText));
    }

    private bool Keep(RegistryRowViewModel row) => Filter switch
    {
        RegistryFilter.SafeToRemove => row.Issue.Risk == RegistryRisk.SafeToRemove,
        RegistryFilter.ToCheck => row.Issue.Risk == RegistryRisk.ToCheck,
        RegistryFilter.Hijackable => row.IsHijackable,
        _ => true,
    };
}
