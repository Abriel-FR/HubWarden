using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Disk.Cleanup;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>One of the largest items of a type, shown before anything is cleaned.</summary>
public sealed record CleanupItemRow(string Name, string AgeText, string SizeText);

/// <summary>One type of data, with its own box to tick.</summary>
public sealed class CleanupRowViewModel : ObservableObject
{
    private const int LargestCount = 8;
    private readonly Action _changed;
    private bool _isSelected;

    /// <summary>Prepares the texts of the row.</summary>
    /// <param name="groupHeader">Title shown above the row, or null when it is not the first of its group.</param>
    /// <param name="changed">Called when the user ticks or unticks the box.</param>
    public CleanupRowViewModel(CleanupResult result, string? groupHeader, bool isSelected, DateTime nowUtc, Action changed)
    {
        ArgumentNullException.ThrowIfNull(result);
        Result = result;
        GroupHeader = groupHeader;
        _isSelected = isSelected;
        _changed = changed;
        Size = result.Size;
        SizeText = Size == 0 ? T("Nothing") : ByteSize.Format(Size);
        CleanText = ByteSize.Format(Size);
        KeptText = ByteSize.Format(result.KeptBytes);
        FilesText = IsRecycleBin ? T("{0} item(s)", Count(result.FileCount)) : T("{0} file(s)", Count(result.FileCount));
        FoldersText = string.Join(Environment.NewLine, result.Category.Folders);
        Largest = [.. result.Items.Take(LargestCount).Select(i => new CleanupItemRow(Path.GetFileName(i.Path), Age(nowUtc - i.LastChangedUtc), ByteSize.Format(i.Size)))];
    }

    public CleanupResult Result { get; }

    public string Title => Result.Category.Title;

    public string Description => Result.Category.Description;

    public string? GroupHeader { get; }

    public bool HasGroupHeader => GroupHeader is not null;

    public long Size { get; }

    public string SizeText { get; }

    public string CleanText { get; }

    public string KeptText { get; }

    public string FilesText { get; }

    public string FoldersText { get; }

    public IReadOnlyList<CleanupItemRow> Largest { get; }

    public bool HasItems => Largest.Count > 0 && !IsRecycleBin;

    /// <summary>The one row emptied for good instead of being moved.</summary>
    public bool IsRecycleBin => Result.Category.Id == CleanupViewModel.RecycleBinId;

    /// <summary>Ticked = the user accepts to clean this type. Kept even when there is nothing to clean today.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                _changed();
            }
        }
    }

    private static string Count(long files) => files.ToString("N0", Numbers);

    private static string Age(TimeSpan age) => age.TotalDays switch
    {
        < 1 => T("today"),
        < 2 => T("1 day"),
        _ => T("{0} days", (int)age.TotalDays),
    };
}
