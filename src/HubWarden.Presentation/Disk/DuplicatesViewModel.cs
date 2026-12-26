using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Modules.Disk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

public sealed class DuplicateFileViewModel(DuplicateFile file, string? protection) : ObservableObject
{
    private bool _isMarked;

    public string Path => file.Path;

    public DateTime LastWriteUtc => file.LastWriteUtc;

    public string ModifiedText => FileDate(file.LastWriteUtc.ToLocalTime());

    /// <summary>Why this copy cannot be removed, or null.</summary>
    public string? Protection { get; } = protection;

    public bool CanMark => Protection is null;

    /// <summary>Checked = will be moved to the Recycle Bin.</summary>
    public bool IsMarked
    {
        get => _isMarked;
        set => SetProperty(ref _isMarked, value && CanMark);
    }
}

public sealed class DuplicateGroupViewModel(DuplicateGroup group, IEnumerable<DuplicateFileViewModel> files)
{
    public long Size => group.Size;

    public ObservableCollection<DuplicateFileViewModel> Files { get; } = new(files);

    public string Header => T("{0} copies of {1} - {2} to free", Files.Count, ByteSize.Format(Size), ByteSize.Format(Size * (Files.Count - 1)));
}

/// <summary>Duplicate files in a folder (story D-08). Copies go to the Recycle Bin only, one copy is always kept.</summary>
public sealed class DuplicatesViewModel : ObservableObject
{
    private readonly Func<string, long, IProgress<ScanProgress>?, CancellationToken, Task<IReadOnlyList<DuplicateGroup>>> _find;
    private readonly IShellFileService? _shell;
    private readonly ProtectedPaths _protected;
    private string _folder;
    private double _minSizeMb = 1;
    private double _progress;
    private bool _isIndeterminate;
    private bool _isBusy;
    private string _status = T("Choose a folder, then search.");

    public DuplicatesViewModel(
        Func<string, long, IProgress<ScanProgress>?, CancellationToken, Task<IReadOnlyList<DuplicateGroup>>> find,
        IShellFileService? shell,
        ProtectedPaths protectedPaths,
        string defaultFolder)
    {
        _find = find;
        _shell = shell;
        _protected = protectedPaths;
        _folder = defaultFolder;
        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !string.IsNullOrWhiteSpace(Folder));
        CancelCommand = SearchCommand.CreateCancelCommand();
        KeepOldestCommand = new RelayCommand(() => MarkAllBut(oldest: true));
        KeepNewestCommand = new RelayCommand(() => MarkAllBut(oldest: false));
        ClearMarksCommand = new RelayCommand(() => ForEachFile(f => f.IsMarked = false));
        RecycleMarkedCommand = new AsyncRelayCommand(RecycleMarkedAsync);
        RevealCommand = new RelayCommand<DuplicateFileViewModel>(Reveal);
    }

    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    public IAsyncRelayCommand SearchCommand { get; }

    public ICommand CancelCommand { get; }

    /// <summary>Marks every copy except the oldest of each group (usually the original).</summary>
    public ICommand KeepOldestCommand { get; }

    public ICommand KeepNewestCommand { get; }

    public ICommand ClearMarksCommand { get; }

    public IAsyncRelayCommand RecycleMarkedCommand { get; }

    /// <summary>Opens File Explorer on a copy, to check it before deciding.</summary>
    public IRelayCommand<DuplicateFileViewModel> RevealCommand { get; }

    /// <summary>Asked with (number of files, bytes) before moving marked copies to the Recycle Bin.</summary>
    public Func<int, long, Task<bool>>? ConfirmAsync { get; set; }

    public string Folder
    {
        get => _folder;
        set
        {
            if (SetProperty(ref _folder, value))
            {
                SearchCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Files smaller than this are ignored (MB).</summary>
    public double MinSizeMb
    {
        get => _minSizeMb;
        set => SetProperty(ref _minSizeMb, double.IsNaN(value) ? 1 : Math.Clamp(value, 0, 100_000));
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        private set => SetProperty(ref _isIndeterminate, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    private IEnumerable<DuplicateFileViewModel> AllFiles => Groups.SelectMany(g => g.Files);

    private void ForEachFile(Action<DuplicateFileViewModel> action)
    {
        foreach (var f in AllFiles)
        {
            action(f);
        }
    }

    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        IsIndeterminate = true;
        Progress = 0;
        Groups.Clear();
        Status = T("Searching {0}...", Folder);
        var progress = new Progress<ScanProgress>(p =>
        {
            IsIndeterminate = p.Percent < 0;
            if (p.Percent >= 0)
            {
                Progress = p.Percent;
            }

            Status = p.Status;
        });

        try
        {
            var minBytes = (long)(MinSizeMb * 1024 * 1024);
            var groups = await _find(Folder, minBytes, progress, cancellationToken);
            foreach (var g in groups)
            {
                Groups.Add(new DuplicateGroupViewModel(g, g.Files.Select(f => new DuplicateFileViewModel(f, _protected.Reason(f.Path)))));
            }

            Status = Groups.Count == 0
                ? T("No duplicates found.")
                : T("{0} group(s) of duplicates, {1} could be freed. Select the copies to remove.", Groups.Count, ByteSize.Format(groups.Sum(g => g.WastedBytes)));
        }
        catch (OperationCanceledException)
        {
            Status = T("Search cancelled.");
        }
#pragma warning disable CA1031 // Shown to the user.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Status = T("Search failed: {0}", ex.Message);
            AppLog.Current.Error("disk", "duplicate search failed", ex);
        }
        finally
        {
            IsBusy = false;
            IsIndeterminate = false;
        }
    }

    private void Reveal(DuplicateFileViewModel? file)
    {
        if (file is null || _shell is null)
        {
            return;
        }

        try
        {
            _shell.Reveal(file.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            Status = T("Could not open File Explorer: {0}", ex.Message);
        }
    }

    private void MarkAllBut(bool oldest)
    {
        foreach (var g in Groups)
        {
            var keep = oldest ? g.Files.MinBy(f => f.LastWriteUtc) : g.Files.MaxBy(f => f.LastWriteUtc);
            foreach (var f in g.Files)
            {
                f.IsMarked = !ReferenceEquals(f, keep);
            }
        }
    }

    private async Task RecycleMarkedAsync()
    {
        if (_shell is null)
        {
            return;
        }

        if (Groups.Any(g => g.Files.All(f => f.IsMarked)))
        {
            Status = T("Keep at least one copy in each group: unselect one file where all are selected.");
            return;
        }

        var marked = Groups.SelectMany(g => g.Files.Where(f => f.IsMarked).Select(f => (Group: g, File: f))).ToList();
        if (marked.Count == 0)
        {
            Status = T("Nothing selected.");
            return;
        }

        var bytes = marked.Sum(m => m.Group.Size);
        if (ConfirmAsync is null || !await ConfirmAsync(marked.Count, bytes))
        {
            return;
        }

        IsBusy = true;
        int moved = 0, failed = 0;
        long freed = 0;
        try
        {
            foreach (var (group, file) in marked)
            {
                // Checked again right before acting, in case the list changed.
                if (_protected.Reason(file.Path) is not null)
                {
                    failed++;
                    continue;
                }

                var result = _shell.MoveToRecycleBin(file.Path);
                if (result.Outcome is RecycleOutcome.Recycled or RecycleOutcome.NotFound)
                {
                    group.Files.Remove(file);
                    moved++;
                    freed += group.Size;
                }
                else
                {
                    failed++;
                }
            }
        }
        finally
        {
            IsBusy = false;
        }

        foreach (var g in Groups.Where(g => g.Files.Count < 2).ToList())
        {
            Groups.Remove(g);
        }

        Status = T("{0} file(s) moved to the Recycle Bin ({1}).", moved, ByteSize.Format(freed)) + (failed > 0 ? " " + T("{0} not moved.", failed) : string.Empty);
    }
}
