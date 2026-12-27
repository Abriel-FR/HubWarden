using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Controls;

namespace HubWarden.App.Controls;

/// <summary>Icon rail of the window: tabs at the top, Help and Settings at the bottom, one selection for both lists.</summary>
public sealed partial class NavRail : UserControl
{
    private NavEntry? _selected;

    public NavRail() => InitializeComponent();

    public event EventHandler<NavEntry>? SelectionChanged;

    public ObservableCollection<NavEntry> Items { get; } = [];

    public ObservableCollection<NavEntry> FooterItems { get; } = [];

    public NavEntry? Find(string id) => Items.Concat(FooterItems).FirstOrDefault(i => i.Id == id);

    public void Select(string id)
    {
        if (Find(id) is { } entry)
        {
            (Items.Contains(entry) ? MainList : FooterList).SelectedItem = entry;
        }
    }

    private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Emptying the other list below also lands here, with nothing selected.
        if (sender is not ListView { SelectedItem: NavEntry entry } list || entry == _selected)
        {
            return;
        }

        _selected = entry;
        (list == MainList ? FooterList : MainList).SelectedItem = null;
        SelectionChanged?.Invoke(this, entry);
    }
}
