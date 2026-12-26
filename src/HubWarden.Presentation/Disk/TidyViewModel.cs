using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Disk.Tidy;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>
/// "Tidy up" part of the Storage tab: suggests where the files of Downloads and the Desktop could go.
/// The user unticks what they refuse and may choose other folders.
/// </summary>
public sealed class TidyViewModel : ObservableObject
{
    private readonly TidyFolders _folders;
    private readonly ProtectedPaths _protected;
    private readonly IShellFileService _shell;
    private readonly AppSettingsStore _settings;
    private readonly TimeProvider _clock;

    // Choices made by hand, kept when the plan is computed again.
    private readonly Dictionary<string, bool> _choices = new(StringComparer.OrdinalIgnoreCase);
    private TidyRowViewModel? _selectedRow;
    private TidyFileViewModel? _selectedFile;
    private bool _isBusy;
    private bool _wasAnalyzed;
    private double _progress;
    private string _status = T("Suggests where your files could go.");

    public TidyViewModel(TidyFolders folders, IShellFileService shell, AppSettingsStore settings, TimeProvider clock)
        : this(folders, ProtectedPaths.ForCurrentUser(), shell, settings, clock)
    {
    }

    public TidyViewModel(TidyFolders folders, ProtectedPaths protectedPaths, IShellFileService shell, AppSettingsStore settings, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(folders);
        _folders = folders;
        _protected = protectedPaths;
        _shell = shell;
        _settings = settings;
        _clock = clock;
        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync, () => IsIdle);
        StopCommand = new RelayCommand(AnalyzeCommand.Cancel);
        RevealCommand = new RelayCommand(Reveal, () => SelectedFile is not null);
        ChooseDestinationCommand = new AsyncRelayCommand(ChooseDestinationAsync, () => IsIdle);
        ResetDestinationCommand = new AsyncRelayCommand(ResetDestinationAsync, () => IsIdle);
        Sources = [.. folders.Sources.Select((path, i) => new TidySourceViewModel(path, i == folders.Sources.Count - 1 ? T("Desktop") : T("Downloads"), Reanalyze))];
    }

    public IReadOnlyList<TidySourceViewModel> Sources { get; }

    public ObservableCollection<TidyRowViewModel> Rows { get; } = [];

    /// <summary>Reads the folders and suggests a plan. Changes nothing.</summary>
    public IAsyncRelayCommand AnalyzeCommand { get; }

    public IRelayCommand StopCommand { get; }

    public IRelayCommand RevealCommand { get; }

    public IAsyncRelayCommand ChooseDestinationCommand { get; }

    public IAsyncRelayCommand ResetDestinationCommand { get; }

    /// <summary>Lets the user pick a folder. Null: cancelled.</summary>
    public Func<Task<string?>>? PickFolderAsync { get; set; }

    /// <summary>Row whose files are shown on the right.</summary>
    public TidyRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                SelectedFile = null;
                OnPropertyChanged(nameof(HasSelectedRow));
            }
        }
    }

    public bool HasSelectedRow => SelectedRow is not null;

    public TidyFileViewModel? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (SetProperty(ref _selectedFile, value))
            {
                RevealCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>"Invoices\EDF\2026" rather than "Invoices\2026". Remembered.</summary>
    public bool GroupByParty
    {
        get => !_settings.Current.TidyByYearOnly;
        set
        {
            if (value != GroupByParty)
            {
                _settings.Update(s => s with { TidyByYearOnly = !value });
                OnPropertyChanged();
                Reanalyze();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                AnalyzeCommand.NotifyCanExecuteChanged();
                ChooseDestinationCommand.NotifyCanExecuteChanged();
                ResetDestinationCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public IReadOnlyList<TidyMove> SelectedMoves => [.. Rows.SelectMany(r => r.Files).Where(f => f.IsSelected).Select(f => f.Move!)];

    public string SelectedText
    {
        get
        {
            var moves = SelectedMoves;
            return N(moves.Count, "{0} file selected · {1}", "{0} files selected · {1}", ByteSize.Format(moves.Sum(m => m.Size)));
        }
    }

    /// <summary>First visit of the tab: analyzes on its own, as it is quick and read-only.</summary>
    public Task ShowAsync() => _wasAnalyzed || IsBusy ? Task.CompletedTask : AnalyzeCommand.ExecuteAsync(null);

    private void Reanalyze()
    {
        if (IsIdle)
        {
            AnalyzeCommand.Execute(null);
        }
    }

    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        Progress = 0;
        Status = T("Looking at your files...");
        try
        {
            var folders = _folders with { Sources = [.. Sources.Where(s => s.IsOn).Select(s => s.Path)] };
            var options = new TidyOptions(GroupByParty, [], Destinations());
            var reporter = new Progress<ScanProgress>(p => Progress = p.Percent);
            var plan = await TidyPlanner.PlanAsync(folders, options, _clock.GetUtcNow().UtcDateTime, reporter, cancellationToken);
            _wasAnalyzed = true;
            ShowPlan(plan);
        }
        catch (OperationCanceledException)
        {
            Status = T("Analysis stopped.");
        }
#pragma warning disable CA1031 // Shown to the user.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Status = T("Analysis failed: {0}", ex.Message);
            AppLog.Current.Error("disk", "tidy up analysis failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowPlan(TidyPlan plan)
    {
        var previous = SelectedRow;
        var chosen = Destinations();
        Rows.Clear();
        string? group = null;
        foreach (var kind in plan.Moves.GroupBy(m => m.Kind).OrderBy(g => g.Key))
        {
            var files = kind.OrderBy(m => m.Folder, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.Path, StringComparer.CurrentCultureIgnoreCase)
                .Select(m => new TidyFileViewModel(m, _folders, _choices.GetValueOrDefault(m.Path, m.SelectedByDefault), OnFileTicked)).ToList();
            var header = TidyText.Group(kind.Key);
            Rows.Add(new TidyRowViewModel(kind.Key, files, header == group ? null : header, _folders, chosen.ContainsKey(kind.Key), () => OnRowTicked(files)));
            group = header;
        }

        if (plan.Kept.Count > 0)
        {
            var kept = plan.Kept.OrderBy(k => k.Reason).ThenBy(k => k.Path, StringComparer.CurrentCultureIgnoreCase).Select(k => new TidyFileViewModel(k)).ToList();
            Rows.Add(new TidyRowViewModel(null, kept, T("Left alone"), _folders, false, () => { }));
        }

        SelectedRow = Rows.FirstOrDefault(r => previous is not null && r.Kind == previous.Kind) ?? Rows.FirstOrDefault();
        Status = plan switch
        {
            { UnreadableFolders.Count: > 0 } => T("Could not read: {0}", string.Join(", ", plan.UnreadableFolders)),
            { Moves.Count: 0 } => T("Nothing to tidy up here."),
            _ => N(plan.FileCount, "{0} file looked at. Untick what you refuse.", "{0} files looked at. Untick what you refuse."),
        };
        RefreshSelection();
    }

    private void OnFileTicked(TidyFileViewModel file)
    {
        _choices[file.Path] = file.IsSelected;
        foreach (var row in Rows.Where(r => r.Kind == file.Move!.Kind))
        {
            row.RefreshState();
        }

        RefreshSelection();
    }

    private void OnRowTicked(List<TidyFileViewModel> files)
    {
        foreach (var file in files)
        {
            _choices[file.Path] = file.IsSelected;
        }

        RefreshSelection();
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectedMoves));
        OnPropertyChanged(nameof(SelectedText));
    }

    private async Task ChooseDestinationAsync()
    {
        if (SelectedRow is not { HasDestination: true, Kind: { } kind } || PickFolderAsync is null || await PickFolderAsync() is not { } folder)
        {
            return;
        }

        if (!Path.IsPathFullyQualified(folder) || IsInAppData(folder) || _protected.Reason(folder) is not null)
        {
            Status = T("This folder belongs to Windows or to programs: choose another one.");
            return;
        }

        SaveDestination(kind, folder);
        await AnalyzeCommand.ExecuteAsync(null);
    }

    private async Task ResetDestinationAsync()
    {
        if (SelectedRow?.Kind is { } kind)
        {
            SaveDestination(kind, null);
            await AnalyzeCommand.ExecuteAsync(null);
        }
    }

    private void SaveDestination(TidyKind kind, string? folder)
    {
        var all = Destinations();
        all.Remove(kind);
        if (folder is not null)
        {
            all[kind] = folder;
        }

        _settings.Update(s => s with { TidyDestinations = all.Count == 0 ? null : all.ToDictionary(d => d.Key.ToString(), d => d.Value) });
    }

    /// <summary>Folders remembered from an earlier choice. The settings file can be edited: checked again here.</summary>
    private Dictionary<TidyKind, string> Destinations()
    {
        var all = new Dictionary<TidyKind, string>();
        foreach (var (name, folder) in _settings.Current.TidyDestinations ?? new Dictionary<string, string>())
        {
            if (Enum.TryParse<TidyKind>(name, out var kind) && Enum.IsDefined(kind) && Path.IsPathFullyQualified(folder)
                && !IsInAppData(folder) && _protected.Reason(folder) is null)
            {
                all[kind] = folder;
            }
        }

        return all;
    }

    private static bool IsInAppData(string folder) => folder.Split('\\', '/').Contains("AppData", StringComparer.OrdinalIgnoreCase);

    private void Reveal()
    {
        try
        {
            _shell.Reveal(SelectedFile!.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            Status = T("Could not open File Explorer: {0}", ex.Message);
        }
    }
}
