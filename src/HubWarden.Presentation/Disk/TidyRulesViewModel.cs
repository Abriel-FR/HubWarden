using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk.Tidy;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>The window where the user writes rules: a few words, a folder, and "+" for one more. Nothing is saved from here.</summary>
public sealed class TidyRulesViewModel : ObservableObject
{
    private readonly TidyFolders _folders;
    private readonly Func<Task<string?>> _pickFolderAsync;
    private readonly Func<string, string?> _problemOf;
    private string? _message;

    /// <summary>Starts from the saved rules, or from an empty line.</summary>
    /// <param name="problemOf">Why a folder cannot be used, or null.</param>
    public TidyRulesViewModel(IReadOnlyList<TidyUserRule> rules, TidyFolders folders, Func<Task<string?>> pickFolderAsync, Func<string, string?> problemOf)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _folders = folders;
        _pickFolderAsync = pickFolderAsync;
        _problemOf = problemOf;
        AddCommand = new RelayCommand(() => Add(string.Empty, null));
        foreach (var rule in rules)
        {
            Add(rule.Words, rule.Folder);
        }

        if (Rules.Count == 0)
        {
            Add(string.Empty, null);
        }
    }

    public ObservableCollection<TidyRuleViewModel> Rules { get; } = [];

    /// <summary>The "+" button.</summary>
    public IRelayCommand AddCommand { get; }

    /// <summary>What prevents saving, or null.</summary>
    public string? Message
    {
        get => _message;
        private set
        {
            if (SetProperty(ref _message, value))
            {
                OnPropertyChanged(nameof(HasMessage));
            }
        }
    }

    public bool HasMessage => Message is not null;

    /// <summary>The rules as written, without the empty lines. Null if one is incomplete, and <see cref="Message"/> says why.</summary>
    public IReadOnlyList<TidyUserRule>? Read()
    {
        var rules = new List<TidyUserRule>();
        foreach (var rule in Rules)
        {
            var words = TidyUserRules.WordsOf(rule.Words);
            if (words.Count == 0 && rule.Folder is null)
            {
                continue;
            }

            if (words.Count == 0 || rule.Folder is null)
            {
                Message = words.Count == 0
                    ? T("Write at least one word for the folder {0}.", rule.FolderText)
                    : T("Choose a folder for: {0}.", string.Join(", ", words));
                return null;
            }

            rules.Add(new TidyUserRule(string.Join(", ", words), rule.Folder));
        }

        Message = null;
        return rules;
    }

    private void Add(string words, string? folder) => Rules.Add(new TidyRuleViewModel(words, folder, _folders, ChooseAsync, r => Rules.Remove(r)));

    private async Task ChooseAsync(TidyRuleViewModel rule)
    {
        if (await _pickFolderAsync() is { } folder)
        {
            Message = _problemOf(folder);
            if (Message is null)
            {
                rule.Folder = folder;
            }
        }
    }
}

/// <summary>One line: "files with one of these words go to this folder".</summary>
public sealed class TidyRuleViewModel : ObservableObject
{
    private readonly TidyFolders _folders;
    private string _words;
    private string? _folder;

    public TidyRuleViewModel(string words, string? folder, TidyFolders folders, Func<TidyRuleViewModel, Task> choose, Action<TidyRuleViewModel> remove)
    {
        _words = words;
        _folder = folder;
        _folders = folders;
        ChooseFolderCommand = new AsyncRelayCommand(() => choose(this));
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    /// <summary>Separated by commas.</summary>
    public string Words
    {
        get => _words;
        set => SetProperty(ref _words, value ?? string.Empty);
    }

    /// <summary>Full path, or null until chosen.</summary>
    public string? Folder
    {
        get => _folder;
        set
        {
            if (SetProperty(ref _folder, value))
            {
                OnPropertyChanged(nameof(FolderText));
            }
        }
    }

    /// <summary>Text of the folder button.</summary>
    public string FolderText => Folder is null ? T("Choose a folder...") : TidyText.Place(Folder, _folders);

    public IAsyncRelayCommand ChooseFolderCommand { get; }

    public IRelayCommand RemoveCommand { get; }
}
