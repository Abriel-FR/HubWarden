using System.Globalization;
using System.Collections.ObjectModel;
using System.Windows.Input;
using HubWarden.Core.Files;
using HubWarden.Core.Health;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Modules.Disk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>"Storage" tab: pick a drive or folder, scan it, browse the size tree.</summary>
public sealed class DiskViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<DriveSummary>> _listDrives;
    private readonly Func<string, long?, IProgress<ScanProgress>?, CancellationToken, Task<DiskNode>> _scan;
    private DriveSummary? _selectedDrive;
    private string? _folder;
    private DiskNode? _root;
    private IReadOnlyList<FileTypeShare> _typeBreakdown = [];
    private double _progress;
    private bool _isIndeterminate;
    private string _status = T("Choose a drive or a folder, then scan.");
    private bool _hasError;
    private bool _isScanning;
    private DiskSortColumn _sortColumn = DiskSortColumn.Size;
    private bool _sortDescending = true;
    private DiskRowViewModel? _selectedRow;
    private readonly HashSet<DiskNode> _expanded = [];
    private readonly IShellFileService? _shell;
    private readonly ProtectedPaths _protected;
    private readonly string? _folderHistoryPath;
    private readonly IDriveHealthReader? _health;

    public DiskViewModel(DiskModule module, IShellFileService shell, IDriveHealthReader health, CleanupViewModel cleanup, TidyViewModel tidy)
        : this(DriveCatalog.GetDrives, DiskScanner.ScanAsync, shell, ProtectedPaths.ForCurrentUser(), FolderHistory.DefaultPath, health)
    {
        ArgumentNullException.ThrowIfNull(module);
        Title = module.Title;
        Description = module.Description;
        Cleanup = cleanup;
        Tidy = tidy;
        cleanup.SpaceFreed += (_, _) => RefreshDrivesCommand.Execute(null);
    }

    public DiskViewModel(
        Func<IReadOnlyList<DriveSummary>> listDrives,
        Func<string, long?, IProgress<ScanProgress>?, CancellationToken, Task<DiskNode>> scan,
        IShellFileService? shell = null,
        ProtectedPaths? protectedPaths = null,
        string? folderHistoryPath = null,
        IDriveHealthReader? health = null)
    {
        _health = health;
        _folderHistoryPath = folderHistoryPath;
        _listDrives = listDrives;
        _scan = scan;
        _shell = shell;
        _protected = protectedPaths ?? new ProtectedPaths([], []);
        Duplicates = new DuplicatesViewModel(DuplicateFinder.FindAsync, shell, _protected, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        RevealCommand = new RelayCommand<DiskRowViewModel>(Reveal);
        RecycleCommand = new AsyncRelayCommand<DiskRowViewModel>(RecycleAsync);
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => ScanTarget is not null);
        CancelCommand = ScanCommand.CreateCancelCommand();
        RefreshDrivesCommand = new AsyncRelayCommand(() =>
        {
            RefreshDrives();
            return RefreshHealthAsync();
        });
        ToggleCommand = new RelayCommand<DiskRowViewModel>(Toggle);
        SortCommand = new RelayCommand<string>(SortBy);
        AnalyzeFolderCommand = new AsyncRelayCommand<DiskRowViewModel>(AnalyzeFolderAsync, row => row is { CanAnalyze: true } && IsIdle);
        UpOneLevelCommand = new AsyncRelayCommand(UpOneLevelAsync, () => ParentTarget is not null && IsIdle);
        ExportCsvCommand = new AsyncRelayCommand(ExportCsvAsync, () => Root is not null && IsIdle);
        RefreshDrives();
    }

    public string Title { get; } = T("Storage");

    public string Description { get; } = string.Empty;

    public ObservableCollection<DriveSummary> Drives { get; } = [];

    /// <summary>One card per drive, in the order of <see cref="Drives"/>.</summary>
    public ObservableCollection<DriveCardViewModel> Cards { get; } = [];

    /// <summary>Card of the selected drive, or null when a folder is the target.</summary>
    public DriveCardViewModel? SelectedCard => Folder is null ? Cards.FirstOrDefault(c => ReferenceEquals(c.Drive, SelectedDrive)) : null;

    /// <summary>Columns of the size tree that fit in the current list width.</summary>
    public DiskColumns Columns { get; } = new();

    /// <summary>Flattened, visible lines of the tree.</summary>
    public ObservableCollection<DiskRowViewModel> Rows { get; } = [];

    public IAsyncRelayCommand ScanCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand RefreshDrivesCommand { get; }

    /// <summary>Expands or collapses a folder line.</summary>
    public IRelayCommand<DiskRowViewModel> ToggleCommand { get; }

    /// <summary>Sorts by a column: "Name", "Size", "Files" or "Modified". Same column again flips the order.</summary>
    public IRelayCommand<string> SortCommand { get; }

    public DiskSortColumn SortColumn
    {
        get => _sortColumn;
        private set => SetProperty(ref _sortColumn, value);
    }

    public bool SortDescending
    {
        get => _sortDescending;
        private set => SetProperty(ref _sortDescending, value);
    }

    /// <summary>D-09: scans this folder line on its own (drill-down, no folder picker).</summary>
    public IAsyncRelayCommand<DiskRowViewModel> AnalyzeFolderCommand { get; }

    /// <summary>Goes back to the parent of the scanned folder (the whole drive at the top) and scans it.</summary>
    public IAsyncRelayCommand UpOneLevelCommand { get; }

    /// <summary>Parent of the current target, or null at the root of a drive.</summary>
    public string? ParentTarget => ScanTarget is { } target ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(target)) : null;

    /// <summary>D-07: saves the scan result as a CSV file chosen by the user.</summary>
    public IAsyncRelayCommand ExportCsvCommand { get; }

    /// <summary>Asks where to save the CSV (suggested file name given); set by the view. Null = cancelled.</summary>
    public Func<string, Task<string?>>? PickCsvPathAsync { get; set; }

    /// <summary>D-05: space of the scanned target split by file type, largest first (empty before a scan).</summary>
    public IReadOnlyList<FileTypeShare> TypeBreakdown
    {
        get => _typeBreakdown;
        private set => SetProperty(ref _typeBreakdown, value);
    }

    /// <summary>"Duplicates" part of the tab.</summary>
    public DuplicatesViewModel Duplicates { get; }

    /// <summary>"Clean-up" part of the tab. Null in tests of the other parts.</summary>
    public CleanupViewModel? Cleanup { get; }

    /// <summary>"Tidy up" part of the tab.</summary>
    public TidyViewModel? Tidy { get; }

    public IRelayCommand<DiskRowViewModel> RevealCommand { get; }

    public IAsyncRelayCommand<DiskRowViewModel> RecycleCommand { get; }

    /// <summary>Asked before sending an item to the Recycle Bin; set by the view (dialog). No answer = no deletion.</summary>
    public Func<DiskRowViewModel, Task<bool>>? ConfirmRecycleAsync { get; set; }

    /// <summary>Raised when items were removed from the tree (the treemap must be redrawn).</summary>
    public event EventHandler? TreeChanged;

    /// <summary>Why this line cannot be sent to the Recycle Bin, or null if it can.</summary>
    public string? ProtectionReason(DiskRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Node.IsVirtual ? T("This line is not a real file.") : _protected.Reason(row.FullPath);
    }

    public DiskRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set => SetProperty(ref _selectedRow, value);
    }

    public DiskNode? Root
    {
        get => _root;
        private set
        {
            if (SetProperty(ref _root, value))
            {
                UpdateTypeBreakdown();
                OnPropertyChanged(nameof(ScanLabel));
                ExportCsvCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public DriveSummary? SelectedDrive
    {
        get => _selectedDrive;
        set
        {
            SetProperty(ref _selectedDrive, value);
            if (value is not null)
            {
                Folder = null;
            }

            OnScanTargetChanged();
        }
    }

    /// <summary>Folder chosen with the folder picker; takes precedence over the drive.</summary>
    public string? Folder
    {
        get => _folder;
        set
        {
            if (SetProperty(ref _folder, value))
            {
                OnScanTargetChanged();
            }
        }
    }

    public string? ScanTarget => Folder ?? SelectedDrive?.RootPath;

    /// <summary>Main button: "Rescan" when the result on screen is already the one of the current target.</summary>
    public string ScanLabel =>
        Root is { } root && ScanTarget is { } target
        && string.Equals(Path.TrimEndingDirectorySeparator(root.FullPath), Path.TrimEndingDirectorySeparator(target), StringComparison.OrdinalIgnoreCase)
            ? T("Rescan")
            : T("Scan");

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

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                ExportCsvCommand.NotifyCanExecuteChanged();
                AnalyzeFolderCommand.NotifyCanExecuteChanged();
                UpOneLevelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsIdle => !IsScanning;

    private void OnScanTargetChanged()
    {
        OnPropertyChanged(nameof(ScanTarget));
        OnPropertyChanged(nameof(ParentTarget));
        OnPropertyChanged(nameof(ScanLabel));
        ScanCommand.NotifyCanExecuteChanged();
        UpOneLevelCommand.NotifyCanExecuteChanged();
    }

    private async Task AnalyzeFolderAsync(DiskRowViewModel? row)
    {
        if (row is not { CanAnalyze: true } || IsScanning)
        {
            return;
        }

        Folder = row.FullPath;
        await ScanCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private async Task UpOneLevelAsync()
    {
        if (ParentTarget is not { } parent || IsScanning)
        {
            return;
        }

        // Back at the root of a listed drive: scan the drive itself (shows the share of used space).
        var drive = Drives.FirstOrDefault(d => string.Equals(d.RootPath, parent, StringComparison.OrdinalIgnoreCase));
        if (drive is not null)
        {
            SelectedDrive = drive;
        }
        else
        {
            Folder = parent;
        }

        await ScanCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private async Task ExportCsvAsync(CancellationToken cancellationToken)
    {
        if (Root is not { } root || PickCsvPathAsync is null)
        {
            return;
        }

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root.FullPath));
        var suggested = $"HubWarden disk {(string.IsNullOrEmpty(name) ? root.FullPath.TrimEnd('\\', ':', '/') : name)} {DateTime.Now:yyyy-MM-dd}";
        if (await PickCsvPathAsync(suggested).ConfigureAwait(true) is not { } path)
        {
            return;
        }

        try
        {
            // UTF-8 with BOM so Excel shows accents; separator of the user's culture so columns split.
            await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            var culture = CultureInfo.CurrentCulture;
            var lines = await DiskCsvExport.WriteAsync(root, writer, culture.TextInfo.ListSeparator, culture, cancellationToken).ConfigureAwait(true);
            HasError = false;
            Status = T("Exported {0} lines to {1}", lines.ToString("N0", culture), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HasError = true;
            Status = T("Could not save the CSV file: {0}", ex.Message);
        }
    }

    private void UpdateTypeBreakdown() => TypeBreakdown = Root is { } root ? FileTypeBreakdown.Of(root) : [];

    /// <summary>Label of a file family, shared by the treemap legend and the type breakdown.</summary>
    public static string FamilyLabel(FileFamily family) => family switch
    {
        FileFamily.DiskImage => T("Disk image"),
        FileFamily.System => T("App/game data"),
        FileFamily.Video => T("Video"),
        FileFamily.Image => T("Image"),
        FileFamily.Audio => T("Audio"),
        FileFamily.Archive => T("Archive"),
        FileFamily.Document => T("Document"),
        FileFamily.Program => T("Program"),
        _ => T("Other"),
    };

    private void RefreshDrives()
    {
        var previous = SelectedDrive?.RootPath;
        Drives.Clear();
        Cards.Clear();
        foreach (var d in _listDrives())
        {
            Drives.Add(d);
            Cards.Add(new DriveCardViewModel(d));
        }

        SelectedDrive = Drives.FirstOrDefault(d => string.Equals(d.RootPath, previous, StringComparison.OrdinalIgnoreCase)) ?? Drives.FirstOrDefault();
    }

    /// <summary>Asks every listed drive for its health, off the UI thread. The cards keep their last answer meanwhile.</summary>
    public async Task RefreshHealthAsync()
    {
        if (_health is not { } reader || Cards.Count == 0)
        {
            return;
        }

        var cards = Cards.ToList();
        try
        {
            var roots = cards.Select(c => c.Drive.RootPath).ToList();
            var health = await Task.Run(() => reader.Read(roots)).ConfigureAwait(true);
            foreach (var card in cards)
            {
                card.Health = health.GetValueOrDefault(card.Drive.RootPath, DriveHealth.NotReported);
            }
        }
#pragma warning disable CA1031 // Health is a bonus: the tab works without it.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("disk", "drive health not read", e);
        }
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        var target = ScanTarget;
        if (target is null)
        {
            return;
        }

        // A whole drive: compare with the used space to show a percentage and what could not be read.
        var isDriveRoot = Folder is null;
        long? expected = isDriveRoot ? SelectedDrive?.UsedBytes : null;

        IsScanning = true;
        HasError = false;
        IsIndeterminate = expected is null;
        Progress = 0;
        Status = T("Scanning {0}...", target);
        Root = null;
        _expanded.Clear();
        Rows.Clear();

        var progress = new Progress<ScanProgress>(p =>
        {
            if (p.Percent >= 0)
            {
                Progress = p.Percent;
            }

            Status = p.Status;
        });

        var started = DateTime.UtcNow;
        using var timing = AppLog.Current.Time("disk", isDriveRoot ? "scan drive" : "scan folder");
        try
        {
            Root = await _scan(target, expected, progress, cancellationToken);
            ShowRoot();
            if (isDriveRoot)
            {
                RememberLargestFolders(Root);
            }

            timing.Details = string.Create(CultureInfo.InvariantCulture, $"files={Root.FileCount} bytes={Root.Size}");
            Status = T("{0}: {1} in {2:N0} files, scanned in {3:0} s.", target, ByteSize.Format(Root.Size), Root.FileCount, (DateTime.UtcNow - started).TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            Status = T("Scan cancelled.");
            timing.Details = "cancelled";
        }
#pragma warning disable CA1031 // Shown to the user instead of crashing the app.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            HasError = true;
            Status = T("Scan failed: {0}", ex.Message);
            timing.Failed = true;
            AppLog.Current.Error("disk", "scan failed", ex);
        }
        finally
        {
            IsScanning = false;
            IsIndeterminate = false;
        }
    }

    private void ShowRoot() => Rebuild();

    /// <summary>Keeps this drive's largest folders for the home page (local file only).</summary>
    private void RememberLargestFolders(DiskNode root)
    {
        if (_folderHistoryPath is null)
        {
            return;
        }

        var folders = root.Children
            .Where(c => c.IsDirectory)
            .OrderByDescending(c => c.Size)
            .Take(FolderHistory.FoldersPerDrive)
            .Select(c => new FolderSize(c.FullPath, c.Size))
            .ToList();
        try
        {
            FolderHistory.Record(_folderHistoryPath, new DriveFolders(root.FullPath, DateTimeOffset.UtcNow, folders));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Current.Error("disk", "folder history not saved", e);
        }
    }

    /// <summary>Rebuilds the visible lines from the tree, keeping expanded folders open.</summary>
    public void Rebuild()
    {
        var selected = SelectedRow?.Node;
        Rows.Clear();
        if (Root is null)
        {
            return;
        }

        AddChildren(Root, 0);
        SelectedRow = selected is null ? null : Rows.FirstOrDefault(r => ReferenceEquals(r.Node, selected));
    }

    /// <summary>Opens every parent folder of <paramref name="node"/> and selects its line.</summary>
    public void Select(DiskNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        for (var p = node.Parent; p is not null && !ReferenceEquals(p, Root); p = p.Parent)
        {
            _expanded.Add(p);
        }

        SelectedRow = null;
        Rebuild();
        SelectedRow = Rows.FirstOrDefault(r => ReferenceEquals(r.Node, node));
    }

    private void AddChildren(DiskNode parent, int depth)
    {
        foreach (var child in Sorted(parent.Children))
        {
            var row = new DiskRowViewModel(child, depth, Columns) { IsExpanded = _expanded.Contains(child) };
            Rows.Add(row);
            if (row.IsExpanded)
            {
                AddChildren(child, depth + 1);
            }
        }
    }

    private void Toggle(DiskRowViewModel? row)
    {
        if (row is null || !row.CanExpand)
        {
            return;
        }

        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        if (row.IsExpanded)
        {
            row.IsExpanded = false;
            _expanded.Remove(row.Node);
            while (index + 1 < Rows.Count && Rows[index + 1].Depth > row.Depth)
            {
                Rows.RemoveAt(index + 1);
            }

            return;
        }

        row.IsExpanded = true;
        _expanded.Add(row.Node);
        var insertAt = index + 1;
        foreach (var child in Sorted(row.Node.Children))
        {
            Rows.Insert(insertAt++, new DiskRowViewModel(child, row.Depth + 1, Columns));
        }
    }

    private void Reveal(DiskRowViewModel? row)
    {
        if (row is null || row.Node.IsVirtual || _shell is null)
        {
            return;
        }

        try
        {
            _shell.Reveal(row.FullPath);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            Status = T("Could not open File Explorer: {0}", ex.Message);
        }
    }

    private async Task RecycleAsync(DiskRowViewModel? row)
    {
        if (row is null || _shell is null)
        {
            return;
        }

        if (ProtectionReason(row) is { } reason)
        {
            Status = $"{row.Name}: {reason}";
            return;
        }

        // Moving user files to the Recycle Bin is undoable from the Recycle Bin itself,
        // so no restore point here (it would not cover personal files anyway).
        if (ConfirmRecycleAsync is null || !await ConfirmRecycleAsync(row))
        {
            return;
        }

        var result = _shell.MoveToRecycleBin(row.FullPath);
        Status = $"{row.Name}: {result.Message}";
        if (result.Outcome is RecycleOutcome.Recycled or RecycleOutcome.NotFound)
        {
            _expanded.Remove(row.Node);
            row.Node.Detach();
            SelectedRow = null;
            Rebuild();
            UpdateTypeBreakdown();
            TreeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SortBy(string? column)
    {
        if (!Enum.TryParse<DiskSortColumn>(column, ignoreCase: true, out var parsed))
        {
            return;
        }

        if (parsed == SortColumn)
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortColumn = parsed;
            SortDescending = parsed != DiskSortColumn.Name;
        }

        Rebuild();
    }

    private IEnumerable<DiskNode> Sorted(IReadOnlyList<DiskNode> nodes)
    {
        IOrderedEnumerable<DiskNode> ordered = SortColumn switch
        {
            DiskSortColumn.Name => SortDescending
                ? nodes.OrderByDescending(n => n.Name, StringComparer.CurrentCultureIgnoreCase)
                : nodes.OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase),
            DiskSortColumn.Files => SortDescending ? nodes.OrderByDescending(n => n.FileCount) : nodes.OrderBy(n => n.FileCount),
            DiskSortColumn.Modified => SortDescending ? nodes.OrderByDescending(n => n.LastWriteUtc) : nodes.OrderBy(n => n.LastWriteUtc),
            _ => SortDescending ? nodes.OrderByDescending(n => n.Size) : nodes.OrderBy(n => n.Size),
        };
        return ordered;
    }
}

public enum DiskSortColumn
{
    Name,
    Size,
    Files,
    Modified,
}
