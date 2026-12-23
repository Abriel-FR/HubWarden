using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Disk.Cleanup;

namespace HubWarden.Presentation.Disk;

/// <summary>
/// "Clean-up" part of the Disk tab: lists old temporary files by type, the user ticks what they accept,
/// confirms, and the items go to the Recycle Bin. The ticked types are remembered on this PC.
/// </summary>
public sealed class CleanupViewModel : ObservableObject
{
    private readonly IReadOnlyList<CleanupCategory> _categories;
    private readonly IRecycleBinService _recycleBin;
    private readonly IShellFileService _shell;
    private readonly AppSettingsStore _settings;
    private readonly TimeProvider _clock;
    private CleanupRowViewModel? _selectedRow;
    private bool _isBusy;
    private double _progress;
    private string _status = "Old temporary files, by type.";
    private string? _resultMessage;
    private bool _wasAnalyzed;

    public CleanupViewModel(IRecycleBinService recycleBin, IShellFileService shell, AppSettingsStore settings, TimeProvider clock)
        : this(CleanupCatalog.ForCurrentUser(), recycleBin, shell, settings, clock)
    {
    }

    public CleanupViewModel(
        IReadOnlyList<CleanupCategory> categories, IRecycleBinService recycleBin, IShellFileService shell, AppSettingsStore settings, TimeProvider clock)
    {
        _categories = categories;
        _recycleBin = recycleBin;
        _shell = shell;
        _settings = settings;
        _clock = clock;
        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync, () => IsIdle);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => IsIdle && SelectedBytes > 0);
        StopCommand = new RelayCommand(() =>
        {
            AnalyzeCommand.Cancel();
            CleanCommand.Cancel();
        });
        RevealCommand = new RelayCommand(Reveal, () => SelectedRow is not null);
    }

    public ObservableCollection<CleanupRowViewModel> Rows { get; } = [];

    /// <summary>Reads the folders. Changes nothing.</summary>
    public IAsyncRelayCommand AnalyzeCommand { get; }

    /// <summary>Asks for confirmation, then moves the ticked types to the Recycle Bin.</summary>
    public IAsyncRelayCommand CleanCommand { get; }

    /// <summary>Stops the analysis, or the clean-up between two items.</summary>
    public ICommand StopCommand { get; }

    public IRelayCommand RevealCommand { get; }

    /// <summary>Asked with the text to show before anything is moved. Without it, nothing is ever cleaned.</summary>
    public Func<string, Task<bool>>? ConfirmAsync { get; set; }

    /// <summary>Row whose content is shown on the right.</summary>
    public CleanupRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelectedRow));
                RevealCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedRow => SelectedRow is not null;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                AnalyzeCommand.NotifyCanExecuteChanged();
                CleanCommand.NotifyCanExecuteChanged();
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

    /// <summary>What the last clean-up did, until the next analysis asked by the user.</summary>
    public string? ResultMessage
    {
        get => _resultMessage;
        private set
        {
            if (SetProperty(ref _resultMessage, value))
            {
                OnPropertyChanged(nameof(HasResult));
            }
        }
    }

    public bool HasResult => ResultMessage is not null;

    public long SelectedBytes => Rows.Where(r => r.IsSelected).Sum(r => r.Size);

    public string SelectedText => $"{ByteSize.Format(SelectedBytes)} selected";

    public string CleanLabel => SelectedBytes > 0 ? $"Clean up {ByteSize.Format(SelectedBytes)}..." : "Clean up";

    /// <summary>First visit of the tab: analyzes on its own, as it is quick and read-only.</summary>
    public Task ShowAsync() => _wasAnalyzed || IsBusy ? Task.CompletedTask : AnalyzeCommand.ExecuteAsync(null);

    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        ResultMessage = null;
        await RunAsync("Analysis", ct => ReadAsync(ct), cancellationToken);
    }

    private async Task CleanAsync(CancellationToken cancellationToken)
    {
        // Snapshot: what the user confirms is exactly what is cleaned.
        var selected = Rows.Where(r => r.IsSelected && r.Size > 0).ToList();
        if (selected.Count == 0 || ConfirmAsync is null || !await ConfirmAsync(ConfirmationText(selected)))
        {
            return;
        }

        await RunAsync(
            "Clean-up",
            async ct =>
            {
                ResultMessage = null;
                Status = "Moving to the Recycle Bin...";
                var outcome = await CleanupRunner.RunAsync([.. selected.Select(r => r.Result)], _recycleBin, Now, Reporter(), ct);
                ResultMessage = Describe(outcome);
                await ReadAsync(CancellationToken.None);
            },
            cancellationToken);
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        Status = "Looking for old temporary files...";
        var now = Now;
        var results = await CleanupScanner.ScanAsync(_categories, now, Reporter(), cancellationToken);
        _wasAnalyzed = true;
        ShowResults(results, now);
    }

    private async Task RunAsync(string name, Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        IsBusy = true;
        Progress = 0;
        try
        {
            await action(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Status = $"{name} stopped.";
        }
#pragma warning disable CA1031 // Shown to the user.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Status = $"{name} failed: {ex.Message}";
            AppLog.Current.Error("disk", "clean-up failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private Progress<ScanProgress> Reporter() => new(p => Progress = p.Percent);

    private void ShowResults(IReadOnlyList<CleanupResult> results, DateTime now)
    {
        var chosen = _settings.Current.CleanupTypes?.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var previous = SelectedRow?.Result.Category.Id;
        Rows.Clear();
        string? group = null;
        foreach (var r in results)
        {
            // A graphics cache of a brand this PC does not have would only be noise.
            if (r.Category.Group == CleanupCatalog.GraphicsGroup && r.Items.Count == 0 && r.KeptBytes == 0)
            {
                continue;
            }

            var ticked = chosen?.Contains(r.Category.Id) ?? r.Category.SelectedByDefault;
            Rows.Add(new CleanupRowViewModel(r, r.Category.Group == group ? null : r.Category.Group, ticked, now, OnTicked));
            group = r.Category.Group;
        }

        SelectedRow = Rows.FirstOrDefault(r => r.Result.Category.Id == previous) ?? Rows.FirstOrDefault();
        var total = Rows.Sum(r => r.Size);
        Status = total == 0
            ? "Nothing to clean: your PC is already tidy."
            : $"{ByteSize.Format(total)} can be cleaned. Tick the types you accept.";
        RefreshSelection();
    }

    private void OnTicked()
    {
        // A type hidden today (no such graphics cache yet) keeps its earlier choice.
        var shown = Rows.Select(r => r.Result.Category.Id).ToHashSet();
        var hidden = (_settings.Current.CleanupTypes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Where(id => !shown.Contains(id));
        var ids = string.Join(',', Rows.Where(r => r.IsSelected).Select(r => r.Result.Category.Id).Concat(hidden));
        _settings.Update(s => s with { CleanupTypes = ids });
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(CleanLabel));
        CleanCommand.NotifyCanExecuteChanged();
    }

    private void Reveal()
    {
        if (SelectedRow?.Result.Category.Folders.FirstOrDefault(Directory.Exists) is not { } folder)
        {
            Status = "This folder does not exist on this PC.";
            return;
        }

        try
        {
            _shell.Reveal(folder);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            Status = $"Could not open File Explorer: {ex.Message}";
        }
    }

    private static string ConfirmationText(IEnumerable<CleanupRowViewModel> rows) =>
        string.Join("\n", rows.Select(r => $"{r.Title}: {r.CleanText}, {r.FilesText}"))
        + "\n\nYou can still restore these files. The space is freed when you empty the Recycle Bin."
        + "\nFiles in use are skipped.";

    private static string Describe(CleanupOutcome o)
    {
        var text = o.MovedFiles == 0
            ? "Nothing was moved."
            : $"{ByteSize.Format(o.MovedBytes)} moved to the Recycle Bin. Empty it to free the space.";
        if (o.SkippedFiles > 0)
        {
            text += string.Create(CultureInfo.InvariantCulture, $" {o.SkippedFiles:N0} file(s) skipped, in use or changed since the analysis.");
        }

        return o.Cancelled ? text + " Stopped before the end." : text;
    }
}
