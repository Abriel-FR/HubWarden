using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Disk.Tidy;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>One file of the plan, with its own box, or a file that stays in place (no box).</summary>
public sealed class TidyFileViewModel : ObservableObject
{
    private readonly Action<TidyFileViewModel>? _changed;
    private bool _isSelected;

    public TidyFileViewModel(TidyMove move, TidyFolders folders, bool isSelected, Action<TidyFileViewModel> changed)
    {
        ArgumentNullException.ThrowIfNull(move);
        Move = move;
        Path = move.Path;
        _isSelected = isSelected;
        _changed = changed;
        var place = move.Folder is null ? T("Recycle Bin") : TidyText.Place(move.Folder, folders);
        Detail = move.Content is null ? $"→ {place} · {TidyText.Why(move)}" : $"→ {place}";
        WordsText = move.Content is null ? null : TidyText.Why(move);
        CloudText = move.Cloud switch
        {
            TidyCloud.Enters => T("OneDrive would send this file online."),
            TidyCloud.Leaves => T("This file would no longer be saved by OneDrive."),
            _ => null,
        };
    }

    public TidyFileViewModel(TidyKept kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        Path = kept.Path;
        Detail = TidyText.Why(kept.Reason);
    }

    /// <summary>Null for a file that stays in place.</summary>
    public TidyMove? Move { get; }

    public bool CanSelect => Move is not null;

    public string Path { get; }

    public string Name => System.IO.Path.GetFileName(Path);

    public string Detail { get; }

    /// <summary>What was found inside the file, when its name was not enough.</summary>
    public string? WordsText { get; }

    public bool HasWordsText => WordsText is not null;

    public string? CloudText { get; }

    public bool HasCloudText => CloudText is not null;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (CanSelect && SetProperty(ref _isSelected, value))
            {
                _changed?.Invoke(this);
            }
        }
    }

    /// <summary>Set by the box of the whole row, which tells the change once.</summary>
    internal void Select(bool value) => SetProperty(ref _isSelected, value, nameof(IsSelected));
}

/// <summary>One kind of file with all its files, or the files that stay in place.</summary>
public sealed class TidyRowViewModel : ObservableObject
{
    private readonly Action _toggled;

    /// <summary>Prepares the texts of the row.</summary>
    /// <param name="kind">Null for the files that stay in place.</param>
    /// <param name="toggled">Called after the box of the row changed all its files.</param>
    public TidyRowViewModel(TidyKind? kind, IReadOnlyList<TidyFileViewModel> files, string? groupHeader, TidyFolders folders, bool isCustomDestination, Action toggled)
    {
        ArgumentNullException.ThrowIfNull(files);
        Kind = kind;
        Files = files;
        GroupHeader = groupHeader;
        IsCustomDestination = isCustomDestination;
        IsRead = files.Any(f => f.Move?.Content is not null);
        ReadText = files.All(f => f.Move?.Content is { IsOcr: true }) ? T("Read by OCR") : T("Read in the text");
        _toggled = toggled;
        Title = kind is { } k ? TidyText.Title(k) : T("Files that stay in place");
        FilesText = N(files.Count, "{0} file", "{0} files");
        Destination = kind is null ? T("Nothing to do: see why on the right") : "→ " + Where(files, folders, kind == TidyKind.Custom);
        SizeText = kind is null ? string.Empty : ByteSize.Format(files.Sum(f => f.Move!.Size));
    }

    public TidyKind? Kind { get; }

    /// <summary>Recognised by the text of the files: to check before accepting.</summary>
    public bool IsRead { get; }

    public string ReadText { get; }

    public IReadOnlyList<TidyFileViewModel> Files { get; }

    public string? GroupHeader { get; }

    public bool HasGroupHeader => GroupHeader is not null;

    public string Title { get; }

    public string Destination { get; }

    public string FilesText { get; }

    public string SizeText { get; }

    public bool CanSelect => Kind is not null;

    /// <summary>The user may choose another folder: not for the Recycle Bin or files that stay.</summary>
    public bool HasDestination => Kind is not (null or TidyKind.Custom or TidyKind.Installer or TidyKind.Archive);

    public bool IsCustomDestination { get; }

    public bool HasParties => Kind is TidyKind.Invoice or TidyKind.BankStatement or TidyKind.Contract;

    /// <summary>True, false, or null when only some files are ticked.</summary>
    public bool? State
    {
        get
        {
            var ticked = Files.Count(f => f.IsSelected);
            return ticked == 0 ? false : ticked == Files.Count ? true : null;
        }
    }

    /// <summary>Ticks every file, or unticks them if they all were.</summary>
    public void Toggle()
    {
        var value = State != true;
        foreach (var file in Files)
        {
            file.Select(value);
        }

        RefreshState();
        _toggled();
    }

    public void TickAll()
    {
        if (State != true)
        {
            Toggle();
        }
    }

    public void RefreshState() => OnPropertyChanged(nameof(State));

    /// <summary>The folder shared by all the files, and how many folders there are below it.</summary>
    private static string Where(IReadOnlyList<TidyFileViewModel> files, TidyFolders folders, bool isCustom)
    {
        var all = files.Select(f => f.Move!.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (all[0] is not { } shared)
        {
            return T("Recycle Bin");
        }

        if (isCustom && all.Count > 1)
        {
            return N(all.Count, "{0} folder", "{0} folders"); // Chosen one by one: they may have nothing in common, not even the drive.
        }

        while (all.Any(f => !f!.Equals(shared, StringComparison.OrdinalIgnoreCase)
            && !f.StartsWith(shared.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
        {
            shared = Path.GetDirectoryName(shared)!;
        }

        var place = TidyText.Place(shared, folders);
        return all.Count == 1 ? place : N(all.Count, "{1} · {0} folder", "{1} · {0} folders", place);
    }
}

/// <summary>A folder whose files can be tidied up.</summary>
public sealed class TidySourceViewModel(string path, string name, bool isOn, Action changed) : ObservableObject
{
    private bool _isOn = isOn;

    public string Path { get; } = path;

    public string Name { get; } = name;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (SetProperty(ref _isOn, value))
            {
                changed();
            }
        }
    }
}

/// <summary>An earlier tidy-up, in the history.</summary>
public sealed class TidyRunViewModel
{
    public TidyRunViewModel(TidyRun run, int undoable)
    {
        ArgumentNullException.ThrowIfNull(run);
        Run = run;
        CanUndo = undoable > 0;
        DateText = FileDate(run.StartedUtc.ToLocalTime());
        var moved = run.Moves.Count;
        Detail = N(moved, "{0} file", "{0} files") + " · " + (run.IsUndone ? T("undone")
            : undoable == 0 ? T("nothing left to put back")
            : undoable < moved ? T("{0} can be put back, the others changed since", undoable)
            : T("can be undone"));
    }

    public TidyRun Run { get; }

    public string DateText { get; }

    public string Detail { get; }

    public bool CanUndo { get; }
}
