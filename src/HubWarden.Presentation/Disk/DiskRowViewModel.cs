using System.Globalization;
using HubWarden.Modules.Disk;
using CommunityToolkit.Mvvm.ComponentModel;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>One line of the size tree (a file or a folder at a given depth).</summary>
public sealed class DiskRowViewModel(DiskNode node, int depth, DiskColumns? columns = null) : ObservableObject
{
    private bool _isExpanded;

    public DiskNode Node { get; } = node;

    public int Depth { get; } = depth;

    /// <summary>Columns shown for every line, shared by the whole list.</summary>
    public DiskColumns Columns { get; } = columns ?? new DiskColumns();

    /// <summary>16 px per level, then 4 px from the 7th level so deep names stay readable.</summary>
    public double IndentWidth => (Math.Min(Depth, 6) * 16.0) + (Math.Max(Depth - 6, 0) * 4.0);

    public string Name => Node.Name;

    public string FullPath => Node.FullPath;

    public bool IsDirectory => Node.IsDirectory;

    /// <summary>A real folder that can be scanned on its own (D-09).</summary>
    public bool CanAnalyze => Node.IsDirectory && !Node.IsVirtual;

    public string IconGlyph => Node.IsVirtual ? "" : Node.IsDirectory ? "" : "";

    public string SizeText => ByteSize.Format(Node.Size);

    /// <summary>Share of the parent folder, 0 to 100.</summary>
    public double Percent => Node.ShareOfParent * 100;

    public string PercentText => Percent.ToString("0.0", Numbers) + " %";

    public string FilesText => Node.IsDirectory ? Node.FileCount.ToString("N0", Numbers) : string.Empty;

    public string ModifiedText => Node.IsVirtual || Node.LastWriteUtc == default
        ? string.Empty
        : FileDate(Node.LastWriteUtc.ToLocalTime());

    public bool CanExpand => Node.HasChildren;

    public string ExpanderGlyph => !CanExpand ? string.Empty : IsExpanded ? "" : "";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpanderGlyph));
            }
        }
    }
}
