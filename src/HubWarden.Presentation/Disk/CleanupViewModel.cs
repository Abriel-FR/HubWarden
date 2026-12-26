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
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>Asked before anything is cleaned.</summary>
public sealed record CleanupQuestion(string Title, string Text, string Yes);

/// <summary>
/// "Clean-up" part of the Storage tab: lists old temporary files by type, the user ticks what they accept,
/// confirms, and the items go to the Recycle Bin. The ticked types are remembered on this PC,
/// except the Recycle Bin itself: emptying it is final, so it starts unticked every time.
/// </summary>
public sealed class CleanupViewModel : ObservableObject
{
    public const string RecycleBinId = "recycle-bin";

    // No folder: the clean-up engine refuses any item of this type, only Windows empties the bin.
    private readonly CleanupCategory _recycleBinCategory = new(
        RecycleBinId, T("Your deleted files"), T("Recycle Bin"), T("All drives. Emptied for good: check inside first."), [], TimeSpan.Zero, false);

    private readonly IReadOnlyList<CleanupCategory> _categories;
    private readonly IRecycleBinService _recycleBin;
    private readonly IShellFileService _shell;
    private readonly AppSettingsStore _settings;
    private readonly TimeProvider _clock;
    private CleanupRowViewModel? _selectedRow;
    private bool _isBusy;
    private double _progress;
    private string _status = T("Old temporary files, by type.");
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
        EmptyRecycleBinCommand = new AsyncRelayCommand(EmptyRecycleBinAsync, () => IsIdle);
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

    /// <summary>Offered after a clean-up, to really free the space. Asks first.</summary>
    public IAsyncRelayCommand EmptyRecycleBinCommand { get; }

    /// <summary>Stops the analysis, or the clean-up between two items.</summary>
    public ICommand StopCommand { get; }

    public IRelayCommand RevealCommand { get; }

    /// <summary>Asked before anything is moved or emptied. Without it, nothing is ever cleaned.</summary>
    public Func<CleanupQuestion, Task<bool>>? ConfirmAsync { get; set; }

    /// <summary>The Recycle Bin was emptied: the free space of the drives is out of date.</summary>
    public event EventHandler? SpaceFreed;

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
                EmptyRecycleBinCommand.NotifyCanExecuteChanged();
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

    /// <summary>Something is in the bin: offer to empty it next to the result of a clean-up.</summary>
    public bool CanEmptyRecycleBin => Rows.Any(r => r.IsRecycleBin && r.Size > 0);

    public long SelectedBytes => Rows.Where(r => r.IsSelected).Sum(r => r.Size);

    public string SelectedText => T("{0} selected", ByteSize.Format(SelectedBytes));

    public string CleanLabel => SelectedBytes > 0 ? T("Clean up {0}...", ByteSize.Format(SelectedBytes)) : T("Clean up");

    /// <summary>First visit of the tab: analyzes on its own, as it is quick and read-only.</summary>
    public Task ShowAsync() => _wasAnalyzed || IsBusy ? Task.CompletedTask : AnalyzeCommand.ExecuteAsync(null);

    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        ResultMessage = null;
        await RunAsync(T("Analysis stopped."), T("Analysis failed: {0}"), ct => ReadAsync(ct), cancellationToken);
    }

    private async Task CleanAsync(CancellationToken cancellationToken)
    {
        // Snapshot: what the user confirms is exactly what is cleaned.
        var selected = Rows.Where(r => r.IsSelected && r.Size > 0).ToList();
        if (selected.Count == 0 || ConfirmAsync is null || !await ConfirmAsync(Question(selected)))
        {
            return;
        }

        await RunAsync(
            T("Clean-up stopped."),
            T("Clean-up failed: {0}"),
            async ct =>
            {
                ResultMessage = null;

                // The bin goes first, so that what is moved right after can still be restored.
                var message = string.Empty;
                if (selected.Any(r => r.IsRecycleBin))
                {
                    message = await EmptyAsync() + " ";
                }

                var results = selected.Where(r => !r.IsRecycleBin).Select(r => r.Result).ToList();
                if (results.Count > 0)
                {
                    Status = T("Moving to the Recycle Bin...");
                    message += Describe(await CleanupRunner.RunAsync(results, _recycleBin, Now, Reporter(), ct));
                }

                ResultMessage = message.TrimEnd();
                await ReadAsync(CancellationToken.None);
            },
            cancellationToken);
    }

    private async Task EmptyRecycleBinAsync()
    {
        var bin = Rows.Where(r => r.IsRecycleBin && r.Size > 0).ToList();
        if (bin.Count == 0 || ConfirmAsync is null || !await ConfirmAsync(Question(bin)))
        {
            return;
        }

        await RunAsync(
            T("Emptying the Recycle Bin stopped."),
            T("Emptying the Recycle Bin failed: {0}"),
            async _ =>
            {
                ResultMessage = await EmptyAsync();
                await ReadAsync(CancellationToken.None);
            },
            CancellationToken.None);
    }

    private async Task<string> EmptyAsync()
    {
        Status = T("Emptying the Recycle Bin...");
        var (before, emptied) = await OwnThread.RunAsync(() => (_recycleBin.Read(), _recycleBin.Empty()), CancellationToken.None);
        SpaceFreed?.Invoke(this, EventArgs.Empty);
        return emptied ? T("Recycle Bin emptied, {0} freed.", ByteSize.Format(before?.Size ?? 0)) : T("Windows could not empty the whole Recycle Bin.");
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        Status = T("Looking for old temporary files...");
        var now = Now;
        var results = await CleanupScanner.ScanAsync(_categories, now, Reporter(), cancellationToken);
        var bin = await OwnThread.RunAsync(_recycleBin.Read, cancellationToken);
        if (bin is not null)
        {
            // One pseudo item, only to show the size and the count.
            CleanupItem[] items = bin.Items == 0 ? [] : [new(T("Recycle Bin"), true, bin.Size, bin.Items, now)];
            results = [.. results, new CleanupResult(_recycleBinCategory, items, 0)];
        }

        _wasAnalyzed = true;
        ShowResults(results, now);
    }

    private async Task RunAsync(string stopped, string failed, Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        IsBusy = true;
        Progress = 0;
        try
        {
            await action(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Status = stopped;
        }
#pragma warning disable CA1031 // Shown to the user.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Status = string.Format(CultureInfo.CurrentCulture, failed, ex.Message);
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
            ? T("Nothing to clean: your PC is already tidy.")
            : T("{0} can be cleaned. Tick the types you accept.", ByteSize.Format(total));
        RefreshSelection();
    }

    private void OnTicked()
    {
        // A type hidden today (no such graphics cache yet) keeps its earlier choice.
        var shown = Rows.Select(r => r.Result.Category.Id).ToHashSet();
        var hidden = (_settings.Current.CleanupTypes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Where(id => !shown.Contains(id));
        var ids = string.Join(',', Rows.Where(r => r.IsSelected && !r.IsRecycleBin).Select(r => r.Result.Category.Id).Concat(hidden));
        _settings.Update(s => s with { CleanupTypes = ids });
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(CanEmptyRecycleBin));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(CleanLabel));
        CleanCommand.NotifyCanExecuteChanged();
    }

    private void Reveal()
    {
        if (SelectedRow is { IsRecycleBin: true })
        {
            TryOpen(_recycleBin.Open);
            return;
        }

        if (SelectedRow?.Result.Category.Folders.FirstOrDefault(Directory.Exists) is not { } folder)
        {
            Status = T("This folder does not exist on this PC.");
            return;
        }

        TryOpen(() => _shell.Reveal(folder));
    }

    private void TryOpen(Action open)
    {
        try
        {
            open();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            Status = T("Could not open File Explorer: {0}", ex.Message);
        }
    }

    private static CleanupQuestion Question(IReadOnlyList<CleanupRowViewModel> rows)
    {
        var bin = rows.FirstOrDefault(r => r.IsRecycleBin);
        var moved = rows.Where(r => !r.IsRecycleBin).ToList();
        var parts = new List<string>();
        if (bin is not null)
        {
            parts.Add(T("Recycle Bin: {0}, {1}. Deleted for good, on all drives.", bin.CleanText, bin.FilesText));
        }

        if (moved.Count > 0)
        {
            parts.Add(string.Join("\n", moved.Select(r => T("{0}: {1}, {2}", r.Title, r.CleanText, r.FilesText))));
            parts.Add(T("You can still restore these files. The space is freed when you empty the Recycle Bin.\nFiles in use are skipped."));
        }

        var text = string.Join("\n\n", parts);
        return (bin, moved.Count) switch
        {
            (null, _) => new CleanupQuestion(T("Move these files to the Recycle Bin?"), text, T("Move to Recycle Bin")),
            (_, 0) => new CleanupQuestion(T("Empty the Recycle Bin?"), text, T("Empty for good")),
            _ => new CleanupQuestion(T("Empty the Recycle Bin, then clean up?"), text, T("Empty and clean up")),
        };
    }

    private static string Describe(CleanupOutcome o)
    {
        var text = o.MovedFiles == 0
            ? T("Nothing was moved.")
            : T("{0} moved to the Recycle Bin. Empty it to free the space.", ByteSize.Format(o.MovedBytes));
        if (o.SkippedFiles > 0)
        {
            text += " " + T("{0} file(s) skipped, in use or changed since the analysis.", o.SkippedFiles.ToString("N0", Numbers));
        }

        return o.Cancelled ? text + " " + T("Stopped before the end.") : text;
    }
}
