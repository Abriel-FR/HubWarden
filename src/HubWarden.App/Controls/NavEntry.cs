using CommunityToolkit.Mvvm.ComponentModel;

namespace HubWarden.App.Controls;

/// <summary>One entry of the icon rail: a tab, Help or Settings.</summary>
public sealed partial class NavEntry(string id, string label, string glyph) : ObservableObject
{
    private int _count;
    private string _dotKind = string.Empty;

    public string Id { get; } = id;

    public string Label { get; } = label;

    public string Glyph { get; } = glyph;

    /// <summary>Counter on the icon (e.g. driver updates found); hidden at zero.</summary>
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(HasCount));
                OnPropertyChanged(nameof(VisibleDot));
            }
        }
    }

    public bool HasCount => Count > 0;

    /// <summary>Brand, Warning or Critical; empty = no dot.</summary>
    public string DotKind
    {
        get => _dotKind;
        set
        {
            if (SetProperty(ref _dotKind, value))
            {
                OnPropertyChanged(nameof(VisibleDot));
            }
        }
    }

    /// <summary>The counter wins over the dot.</summary>
    public string VisibleDot => HasCount ? string.Empty : DotKind;

    /// <summary>Name given by screen readers to the list item.</summary>
    public override string ToString() => HasCount ? $"{Label}, {Count}" : Label;
}
