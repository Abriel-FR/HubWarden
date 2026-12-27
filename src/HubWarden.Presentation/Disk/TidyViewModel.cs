using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Documents;
using HubWarden.Core.Files;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Disk.Cleanup;
using HubWarden.Modules.Disk.Tidy;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>Asked before files are moved.</summary>
public sealed record TidyQuestion(string Title, string Text, string Yes);

/// <summary>Asked before documents are read.</summary>
/// <param name="Ocr">Text of the box that adds the text recognition of pictures. Null: no box.</param>
/// <param name="OcrDetail">Small text below the box.</param>
public sealed record TidyReadQuestion(string Title, string Text, string? Ocr, string OcrDetail);

/// <summary>Answer to <see cref="TidyReadQuestion"/>.</summary>
public enum TidyReadAnswer
{
    Cancel,
    Text,
    TextAndOcr,
}

/// <summary>
/// "Tidy up" part of the Storage tab: suggests where the files of Downloads and the Desktop could go.
/// The user unticks what they refuse, may choose other folders, confirms, and can put everything back.
/// </summary>
public sealed class TidyViewModel : ObservableObject
{
    private readonly TidyFolders _folders;
    private readonly TidyJournal _journal;
    private readonly IFileMoveService _files;
    private readonly IRecycleBinService _recycleBin;
    private readonly ProtectedPaths _protected;
    private readonly IShellFileService _shell;
    private readonly AppSettingsStore _settings;
    private readonly IDocumentReader _reader;
    private readonly TimeProvider _clock;

    // What the reader found, by path. Never saved: only our own words, a supplier and a date are kept, not the text.
    private readonly Dictionary<string, TidyReading> _readings = new(StringComparer.OrdinalIgnoreCase);
    private List<TidyKept> _toRead = [];
    private List<TidyKept> _toRecognize = [];

    // Choices made by hand, kept when the plan is computed again.
    private readonly Dictionary<string, bool> _choices = new(StringComparer.OrdinalIgnoreCase);
    private TidyRowViewModel? _selectedRow;
    private TidyFileViewModel? _selectedFile;
    private bool _isBusy;
    private bool _wasAnalyzed;
    private double _progress;
    private string? _resultMessage;
    private bool _resultIsWarning;
    private string? _lastJournal;
    private string _status = T("Suggests where your files could go.");

    public TidyViewModel(
        TidyFolders folders, TidyJournal journal, IFileMoveService files, IRecycleBinService recycleBin, IShellFileService shell, IDocumentReader reader,
        AppSettingsStore settings, TimeProvider clock)
        : this(folders, ProtectedPaths.ForCurrentUser(protectAppData: true), journal, files, recycleBin, shell, reader, settings, clock)
    {
    }

    public TidyViewModel(
        TidyFolders folders, ProtectedPaths protectedPaths, TidyJournal journal, IFileMoveService files, IRecycleBinService recycleBin, IShellFileService shell,
        IDocumentReader reader, AppSettingsStore settings, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(folders);
        _folders = folders;
        _protected = protectedPaths;
        _journal = journal;
        _files = files;
        _recycleBin = recycleBin;
        _shell = shell;
        _reader = reader;
        _settings = settings;
        _clock = clock;
        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync, () => IsIdle);
        ReadCommand = new AsyncRelayCommand(ReadContentAsync, () => IsIdle && CanRead);
        TidyCommand = new AsyncRelayCommand(TidyAsync, () => IsIdle && SelectedMoves.Count > 0);
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => IsIdle && CanUndo);
        UndoRunCommand = new AsyncRelayCommand<TidyRunViewModel>(UndoRunAsync, run => IsIdle && run is { CanUndo: true });
        StopCommand = new RelayCommand(() =>
        {
            AnalyzeCommand.Cancel();
            ReadCommand.Cancel();
            TidyCommand.Cancel();
            UndoCommand.Cancel();
            UndoRunCommand.Cancel();
        });
        RevealCommand = new RelayCommand(Reveal, () => SelectedFile is not null);
        OpenCommand = new RelayCommand(Open, () => SelectedFile?.Move?.Content is not null);
        ChooseDestinationCommand = new AsyncRelayCommand(ChooseDestinationAsync, () => IsIdle);
        ResetDestinationCommand = new AsyncRelayCommand(ResetDestinationAsync, () => IsIdle);
        AddSourceCommand = new AsyncRelayCommand(AddSourceAsync, () => IsIdle);
        var saved = settings.Current.TidySources;
        for (var i = 0; i < folders.Sources.Count; i++)
        {
            var path = folders.Sources[i];
            var name = i == folders.Sources.Count - 1 ? T("Desktop") : T("Downloads");
            Sources.Add(new TidySourceViewModel(path, name, saved?.Contains(path, StringComparer.OrdinalIgnoreCase) ?? true, OnSourcesChanged));
        }

        foreach (var path in saved ?? [])
        {
            if (!HasSource(path) && IsAllowed(path))
            {
                Sources.Add(new TidySourceViewModel(path, Path.GetFileName(path), true, OnSourcesChanged));
            }
        }
    }

    public ObservableCollection<TidySourceViewModel> Sources { get; } = [];

    /// <summary>Earlier tidy-ups, the latest first.</summary>
    public ObservableCollection<TidyRunViewModel> History { get; } = [];

    public bool HasNoHistory => History.Count == 0;

    public ObservableCollection<TidyRowViewModel> Rows { get; } = [];

    /// <summary>Reads the folders and suggests a plan. Changes nothing.</summary>
    public IAsyncRelayCommand AnalyzeCommand { get; }

    /// <summary>Asks for confirmation, then reads the documents whose name is not enough, on this PC and in an isolated process.</summary>
    public IAsyncRelayCommand ReadCommand { get; }

    /// <summary>Asks for confirmation, then moves the ticked files.</summary>
    public IAsyncRelayCommand TidyCommand { get; }

    /// <summary>Puts back the files of the tidy-up that has just been done.</summary>
    public IAsyncRelayCommand UndoCommand { get; }

    /// <summary>Stops the analysis, or the moves between two files.</summary>
    public IRelayCommand StopCommand { get; }

    public IRelayCommand RevealCommand { get; }

    /// <summary>Opens a document recognised by its text, to check it.</summary>
    public IRelayCommand OpenCommand { get; }

    /// <summary>Adds a folder to look at. Remembered as long as its box is ticked.</summary>
    public IAsyncRelayCommand AddSourceCommand { get; }

    /// <summary>Asks for confirmation, then puts back the files of an earlier tidy-up.</summary>
    public IAsyncRelayCommand<TidyRunViewModel> UndoRunCommand { get; }

    public IAsyncRelayCommand ChooseDestinationCommand { get; }

    public IAsyncRelayCommand ResetDestinationCommand { get; }

    /// <summary>Asked before anything is moved. Without it, nothing ever moves.</summary>
    public Func<TidyQuestion, Task<bool>>? ConfirmAsync { get; set; }

    /// <summary>Asked before any document is read. Without it, nothing is ever read.</summary>
    public Func<TidyReadQuestion, Task<TidyReadAnswer>>? ConfirmReadAsync { get; set; }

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
                OpenCommand.NotifyCanExecuteChanged();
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

    /// <summary>Suppliers added by the user, one per line: "Dupont", or "EDF = Electricity" to choose the folder name.</summary>
    public string Suppliers
    {
        get => _settings.Current.TidySuppliers ?? string.Empty;
        set
        {
            var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (text != _settings.Current.TidySuppliers)
            {
                _settings.Update(s => s with { TidySuppliers = text });
                OnPropertyChanged();
                _readings.Clear(); // The texts were not kept: they have to be read again to look for the new names.
                Reanalyze();
            }
        }
    }

    /// <summary>Rules written by the user. The settings file can be edited: checked again here.</summary>
    private List<TidyUserRule> Rules =>
        [.. (_settings.Current.TidyUserRules ?? []).Where(r => r is { Words: not null, Folder: not null } && IsAllowed(r.Folder))];

    /// <summary>A copy of the rules to edit in their window.</summary>
    public TidyRulesViewModel EditRules() => new(Rules, _folders, () => PickFolderAsync?.Invoke() ?? Task.FromResult<string?>(null), ProblemOf);

    /// <summary>Saves the rules and applies them. False if one is incomplete: the window says which.</summary>
    public bool TrySaveRules(TidyRulesViewModel edited)
    {
        ArgumentNullException.ThrowIfNull(edited);
        if (edited.Read() is not { } rules)
        {
            return false;
        }

        if (!rules.SequenceEqual(Rules))
        {
            _settings.Update(s => s with { TidyUserRules = rules.Count == 0 ? null : rules });

            // The texts were not kept: those that said nothing can be read again with the new words. The others stay recognised.
            foreach (var (path, _) in _readings.Where(r => r.Value is { Status: DocumentStatus.Read, Content: null or { Folder: not null } }).ToList())
            {
                _readings.Remove(path);
            }

            Reanalyze();
        }

        return true;
    }

    /// <summary>Why files cannot go to a folder, or null.</summary>
    private string? ProblemOf(string folder) =>
        !IsAllowed(folder) ? T("This folder belongs to Windows or to programs: choose another one.")
        : !Sources.Any(s => string.Equals(Path.GetPathRoot(s.Path), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase))
            ? T("This folder is on another drive than your folders to tidy up: files cannot go there.")
        : null;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                AnalyzeCommand.NotifyCanExecuteChanged();
                ReadCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(ShowReadOffer));
                ChooseDestinationCommand.NotifyCanExecuteChanged();
                ResetDestinationCommand.NotifyCanExecuteChanged();
                AddSourceCommand.NotifyCanExecuteChanged();
                UndoRunCommand.NotifyCanExecuteChanged();
                TidyCommand.NotifyCanExecuteChanged();
                UndoCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsIdle => !IsBusy;

    /// <summary>Some documents are not recognised by their name and could be read.</summary>
    public bool CanRead => _toRead.Count + _toRecognize.Count > 0;

    public bool ShowReadOffer => CanRead && IsIdle;

    public string ReadOffer => _toRead.Count == 0
        ? N(_toRecognize.Count, "{0} scan or picture could be read with OCR.", "{0} scans or pictures could be read with OCR.")
        : N(_toRead.Count, "The name of {0} document says too little.", "The names of {0} documents say too little.");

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

    /// <summary>What the last tidy-up or undo did, until the next analysis asked by the user.</summary>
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

    /// <summary>It stopped on a protected folder.</summary>
    public bool ResultIsWarning
    {
        get => _resultIsWarning;
        private set => SetProperty(ref _resultIsWarning, value);
    }

    public bool CanUndo => _lastJournal is not null;

    /// <summary>Files left unticked because of OneDrive: said here, as it may be most of them.</summary>
    public string Hint
    {
        get
        {
            var cloud = Rows.SelectMany(r => r.Files).Count(f => f is { IsSelected: false, Move.Cloud: not TidyCloud.None });
            return cloud == 0
                ? T("Nothing moves without your confirmation. Each move can be undone.")
                : N(cloud, "{0} file is not ticked: moving it changes what OneDrive saves online.", "{0} files are not ticked: moving them changes what OneDrive saves online.");
        }
    }

    public string TidyLabel => SelectedMoves.Count is var n and > 0 ? N(n, "Tidy up {0} file...", "Tidy up {0} files...") : T("Tidy up now");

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

    private Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        SetResult(null, false, null);
        return RunAsync(T("Analysis stopped."), T("Analysis failed: {0}"), ReadAsync, cancellationToken);
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        Status = T("Looking at your files...");
        var folders = _folders with { Sources = [.. Sources.Where(s => s.IsOn).Select(s => s.Path)] };
        var options = new TidyOptions(GroupByParty, TidyParty.Parse(Suppliers), Destinations()) { Readings = new Dictionary<string, TidyReading>(_readings, _readings.Comparer), Rules = Rules };
        var plan = await TidyPlanner.PlanAsync(folders, options, Now, Reporter(), cancellationToken);
        _wasAnalyzed = true;
        ShowPlan(plan);
    }

    private async Task ReadContentAsync(CancellationToken cancellationToken)
    {
        if (!CanRead || ConfirmReadAsync is null)
        {
            return;
        }

        var answer = await ConfirmReadAsync(ReadQuestion());
        if (answer == TidyReadAnswer.Cancel)
        {
            return;
        }

        var useOcr = answer == TidyReadAnswer.TextAndOcr;
        var files = useOcr ? [.. _toRead, .. _toRecognize] : _toRead;
        await RunAsync(
            T("Reading stopped."),
            T("Reading failed: {0}"),
            async ct =>
            {
                SetResult(null, false, null);
                using var timing = AppLog.Current.Time("disk", "read documents"); // On disk before the reader starts. No name of file.
                timing.Details = $"files={files.Count}";
                var suppliers = TidyParty.Parse(Suppliers);
                var rules = Rules;
                string? problem = null;
                string? noOcr = null;
                for (var i = 0; i < files.Count && !ct.IsCancellationRequested && problem is null; i++)
                {
                    Status = T("Reading on this PC: {0} of {1} · {2}", i + 1, files.Count, Path.GetFileName(files[i].Path));
                    Progress = 100.0 * i / files.Count;
                    switch (await ReadOneAsync(files[i], useOcr, suppliers, rules, ct))
                    {
                        case DocumentStatus.ReaderBlocked:
                            problem = T("The content could not be read: your antivirus or Windows may have blocked the reader of HubWarden. Tidying up by name still works.");
                            break;
                        case DocumentStatus.NoOcr:
                            // Goes on with the files that have a text.
                            useOcr = false;
                            noOcr = T("Windows has no text recognition for your language on this PC. You can add it in Windows Settings > Time & language > Language & region.");
                            files = _toRead;
                            break;
                    }
                }

                problem ??= noOcr;

                if (problem is not null)
                {
                    SetResult(problem, true, null);
                }

                // Stopped halfway: what was read is shown.
                await ReadAsync(CancellationToken.None);
            },
            cancellationToken);
    }

    private TidyReadQuestion ReadQuestion()
    {
        var safe = T("The files are read by a separate program that has no access to the Internet or to your folders, and that cannot change or start anything.");
        var slower = T("Slower and less reliable: letters may be misread.");
        return _toRead.Count == 0
            ? new TidyReadQuestion(
                N(_toRecognize.Count, "Read {0} scan or picture with OCR?", "Read {0} scans or pictures with OCR?"),
                T("The text recognition of Windows (OCR) looks for words in the pictures, on this PC only: nothing is sent, and the text is not kept.") + " " + slower + "\n\n" + safe,
                null,
                string.Empty)
            : new TidyReadQuestion(
                N(_toRead.Count, "Read the content of {0} file?", "Read the content of {0} files?"),
                T("Their names are not enough to recognise them. HubWarden can read the start of the text, on this PC only: nothing is sent, and the text is not kept.") + "\n\n" + safe,
                T("Also read scans and photos of documents (OCR)"),
                slower + " " + (_toRecognize.Count == 0
                    ? T("Used for the PDF files without text.")
                    : N(_toRecognize.Count, "{0} picture, and the PDF files without text.", "{0} pictures, and the PDF files without text.")));
    }

    /// <summary>Reads one file and remembers what it says. The status tells if going on is useful.</summary>
    private async Task<DocumentStatus?> ReadOneAsync(
        TidyKept file, bool useOcr, IReadOnlyList<TidyParty> suppliers, IReadOnlyList<TidyUserRule> rules, CancellationToken cancellationToken)
    {
        try
        {
            var text = await _reader.ReadAsync(file.Path, useOcr, cancellationToken);
            if (text.Status is DocumentStatus.ReaderBlocked)
            {
                return text.Status;
            }

            var now = _clock.GetLocalNow().DateTime;
            var content = text.Status == DocumentStatus.Read
                ? await OwnThread.RunAsync(
                    () => TidyTextRules.Recognize(text.Text, suppliers, now, text.IsOcr) ?? TidyUserRules.FindInText(rules, text.Text, text.IsOcr), cancellationToken)
                : null;

            // A scan stays a scan when Windows has no text recognition: it can be tried again once added.
            var status = text.Status == DocumentStatus.NoOcr ? DocumentStatus.NoText : text.Status;
            if (text.Status != DocumentStatus.NoOcr || DocumentFormats.Of(file.Path) != DocumentFormat.Picture)
            {
                _readings[file.Path] = new TidyReading(file.ChangedUtc, file.Size, status, content is null ? null : content with { IsOcr = text.IsOcr })
                {
                    OcrTried = useOcr && text.Status != DocumentStatus.NoOcr,
                };
            }

            return text.Status;
        }
        catch (OperationCanceledException)
        {
            return null; // This file is not read; the caller stops.
        }
    }

    private async Task TidyAsync(CancellationToken cancellationToken)
    {
        // Snapshot: what the user confirms is exactly what is moved.
        var moves = SelectedMoves;
        if (moves.Count == 0 || ConfirmAsync is null || !await ConfirmAsync(Question(moves)))
        {
            return;
        }

        await RunAsync(
            T("Tidy-up stopped."),
            T("Tidy-up failed: {0}"),
            async ct =>
            {
                SetResult(null, false, null);
                Status = T("Moving your files...");
                var outcome = await TidyRunner.RunAsync(moves, _journal, _files, _recycleBin, Now, Reporter(), ct);
                SetResult(Describe(outcome), outcome.DeniedFolder is not null, outcome.Journal);
                await ReadAsync(CancellationToken.None);
            },
            cancellationToken);
    }

    /// <summary>Reads the earlier tidy-ups and checks which files are still where they were put.</summary>
    public async Task LoadHistoryAsync()
    {
        var runs = await OwnThread.RunAsync(
            () => _journal.Read().Where(r => r.Moves.Count > 0).Select(r => (Run: r, Undoable: TidyRunner.CountUndoable(r))).ToList(), CancellationToken.None);
        History.Clear();
        foreach (var (run, undoable) in runs)
        {
            History.Add(new TidyRunViewModel(run, undoable));
        }

        OnPropertyChanged(nameof(HasNoHistory));
    }

    private async Task UndoAsync(CancellationToken cancellationToken)
    {
        if (_lastJournal is not { } journal || TidyJournal.Load(journal) is not { } run)
        {
            SetResult(T("The list of moves could not be read."), true, null);
            return;
        }

        await UndoAsync(run, cancellationToken);
    }

    private async Task UndoRunAsync(TidyRunViewModel? row, CancellationToken cancellationToken)
    {
        if (row is null || ConfirmAsync is null || !await ConfirmAsync(new TidyQuestion(
            T("Undo the tidy-up of {0}?", row.DateText),
            T("The files go back to their old folders. A file changed since, or whose old place is taken, stays where it is."),
            T("Put back"))))
        {
            return;
        }

        await UndoAsync(row.Run, cancellationToken);
    }

    private async Task UndoAsync(TidyRun run, CancellationToken cancellationToken)
    {
        await RunAsync(
            T("Undo stopped."),
            T("Undo failed: {0}"),
            async ct =>
            {
                Status = T("Putting your files back...");
                var outcome = await TidyRunner.UndoAsync(run, _files, Reporter(), ct);
                SetResult(DescribeUndo(outcome), outcome.DeniedFolder is not null, outcome.NotTried > 0 ? run.File : null);
                await ReadAsync(CancellationToken.None);
            },
            cancellationToken);
    }

    private void SetResult(string? message, bool isWarning, string? journal)
    {
        _lastJournal = journal;
        ResultIsWarning = isWarning;
        ResultMessage = message;
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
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
            AppLog.Current.Error("disk", "tidy up failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private Progress<ScanProgress> Reporter() => new(p => Progress = p.Percent);

    private static TidyQuestion Question(IReadOnlyList<TidyMove> moves)
    {
        var moved = moves.Where(m => !m.ToRecycleBin).ToList();
        var parts = new List<string>();
        if (moved.Count > 0)
        {
            parts.Add(string.Join('\n', moved.GroupBy(m => m.Kind).OrderBy(g => g.Key).Select(g =>
                T("{0}: {1}", TidyText.Title(g.Key), N(g.Count(), "{0} file", "{0} files")))));
            parts.Add(T("No file is replaced: if a name is already taken, a number is added. You can put everything back afterwards."));
            var created = moved.Where(m => !m.FolderExists).Select(m => m.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (created > 0)
            {
                parts.Add(N(created, "{0} folder will be created.", "{0} folders will be created."));
            }
        }

        if (moves.Count > moved.Count)
        {
            parts.Add(N(moves.Count - moved.Count, "{0} file goes to the Recycle Bin: restore it from there if needed.", "{0} files go to the Recycle Bin: restore them from there if needed."));
        }

        var enters = moved.Count(m => m.Cloud == TidyCloud.Enters);
        if (enters > 0)
        {
            parts.Add(N(enters, "{0} file will be sent online by OneDrive.", "{0} files will be sent online by OneDrive."));
        }

        var leaves = moved.Count(m => m.Cloud == TidyCloud.Leaves);
        if (leaves > 0)
        {
            parts.Add(N(leaves, "{0} file will no longer be saved online by OneDrive.", "{0} files will no longer be saved online by OneDrive."));
        }

        return new TidyQuestion(N(moves.Count, "Tidy up {0} file?", "Tidy up {0} files?"), string.Join("\n\n", parts), T("Tidy up now"));
    }

    private string Describe(TidyOutcome o)
    {
        var parts = new List<string> { N(o.Moved, "{0} file tidied up.", "{0} files tidied up.") };
        if (o.Recycled > 0)
        {
            parts.Add(N(o.Recycled, "{0} file moved to the Recycle Bin.", "{0} files moved to the Recycle Bin."));
        }

        AddRest(parts, o);
        return string.Join(' ', parts);
    }

    private string DescribeUndo(TidyOutcome o)
    {
        var parts = new List<string> { N(o.Moved, "{0} file put back.", "{0} files put back.") };
        AddRest(parts, o);
        return string.Join(' ', parts);
    }

    private void AddRest(List<string> parts, TidyOutcome o)
    {
        if (o.Skipped > 0)
        {
            parts.Add(N(o.Skipped, "{0} file left in place: open, changed, or name taken.", "{0} files left in place: open, changed, or name taken."));
        }

        if (o.NotTried > 0)
        {
            parts.Add(N(o.NotTried, "{0} file not touched.", "{0} files not touched."));
        }

        if (o.DeniedFolder is not null)
        {
            parts.Add(T(
                "Access refused to {0}: your antivirus or Windows may protect this folder against ransomware. You can allow HubWarden there, or choose another folder.",
                TidyText.Place(o.DeniedFolder, _folders)));
        }
    }

    private void ShowPlan(TidyPlan plan)
    {
        var previous = SelectedRow;
        var chosen = Destinations();
        Rows.Clear();
        string? group = null;
        foreach (var kind in plan.Moves.GroupBy(m => (IsRead: m.Content is not null, m.Kind)).OrderBy(g => g.Key))
        {
            var files = kind.OrderBy(m => m.Folder, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.Path, StringComparer.CurrentCultureIgnoreCase)
                .Select(m => new TidyFileViewModel(m, _folders, _choices.GetValueOrDefault(m.Path, m.SelectedByDefault), OnFileTicked)).ToList();
            var header = kind.Key.IsRead ? T("Recognised by their content, to check") : TidyText.Group(kind.Key.Kind);
            Rows.Add(new TidyRowViewModel(kind.Key.Kind, files, header == group ? null : header, _folders, chosen.ContainsKey(kind.Key.Kind), () => OnRowTicked(files)));
            group = header;
        }

        if (plan.Kept.Count > 0)
        {
            var kept = plan.Kept.OrderBy(k => k.Reason).ThenBy(k => k.Path, StringComparer.CurrentCultureIgnoreCase).Select(k => new TidyFileViewModel(k)).ToList();
            Rows.Add(new TidyRowViewModel(null, kept, T("Left alone"), _folders, false, () => { }));
        }

        SelectedRow = Rows.FirstOrDefault(r => previous is not null && r.Kind == previous.Kind && r.IsRead == previous.IsRead) ?? Rows.FirstOrDefault();
        List<TidyKept> unknown =
        [
            .. plan.Kept.Where(k => k.Reason is TidyKeepReason.Unknown or TidyKeepReason.NoText),
            .. plan.Moves.Where(m => m is { Kind: TidyKind.Scan or TidyKind.Picture, Content: null }).Select(m => new TidyKept(m.Path, m.Size, m.ChangedUtc, TidyKeepReason.Unknown)),
        ];
        _toRead = [.. unknown.Where(f => DocumentFormats.Of(f.Path) is not (null or DocumentFormat.Picture) && ReadingOf(f) is null)];
        _toRecognize =
        [
            .. unknown.Where(f => DocumentFormats.Of(f.Path) == DocumentFormat.Picture
                ? ReadingOf(f) is null
                : ReadingOf(f) is { Status: DocumentStatus.NoText, OcrTried: false } && DocumentFormats.Of(f.Path) == DocumentFormat.Pdf),
        ];
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(ShowReadOffer));
        OnPropertyChanged(nameof(ReadOffer));
        ReadCommand.NotifyCanExecuteChanged();
        var read = plan.Moves.Count(m => m.Content is not null);
        Status = plan switch
        {
            { UnreadableFolders.Count: > 0 } => T("Could not read: {0}", string.Join(", ", plan.UnreadableFolders)),
            { Moves.Count: 0 } => T("Nothing to tidy up here."),
            _ when read > 0 => N(read, "{0} file recognised by its content: check it, then tick it if you agree.", "{0} files recognised by their content: check them, then tick those you accept."),
            _ => N(plan.FileCount, "{0} file looked at. Untick what you refuse.", "{0} files looked at. Untick what you refuse."),
        };
        RefreshSelection();
    }

    private TidyReading? ReadingOf(TidyKept file) =>
        _readings.TryGetValue(file.Path, out var reading) && reading.IsValidFor(file.ChangedUtc, file.Size) ? reading : null;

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
        OnPropertyChanged(nameof(TidyLabel));
        OnPropertyChanged(nameof(Hint));
        TidyCommand.NotifyCanExecuteChanged();
    }

    private async Task ChooseDestinationAsync()
    {
        if (SelectedRow is not { HasDestination: true, Kind: { } kind } || PickFolderAsync is null || await PickFolderAsync() is not { } folder)
        {
            return;
        }

        if (!IsAllowed(folder))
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
            if (Enum.TryParse<TidyKind>(name, out var kind) && Enum.IsDefined(kind) && IsAllowed(folder))
            {
                all[kind] = folder;
            }
        }

        return all;
    }

    private async Task AddSourceAsync()
    {
        if (PickFolderAsync is null || await PickFolderAsync() is not { } folder)
        {
            return;
        }

        if (!IsAllowed(folder))
        {
            Status = T("This folder belongs to Windows or to programs: choose another one.");
            return;
        }

        if (Sources.FirstOrDefault(s => s.Path.Equals(folder, StringComparison.OrdinalIgnoreCase)) is { } known)
        {
            known.IsOn = true;
            return;
        }

        Sources.Add(new TidySourceViewModel(folder, Path.GetFileName(folder), true, OnSourcesChanged));
        OnSourcesChanged();
    }

    private void OnSourcesChanged()
    {
        _settings.Update(s => s with { TidySources = [.. Sources.Where(f => f.IsOn).Select(f => f.Path)] });
        Reanalyze();
    }

    private bool HasSource(string path) => Sources.Any(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Neither a whole drive, nor a folder of Windows, of programs or of their data.</summary>
    private bool IsAllowed(string folder) => Path.IsPathFullyQualified(folder) && _protected.Reason(folder) is null;

    private void Open()
    {
        try
        {
            _shell.OpenDocument(SelectedFile!.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or IOException)
        {
            Status = T("Could not open the file: {0}", ex.Message);
        }
    }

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
