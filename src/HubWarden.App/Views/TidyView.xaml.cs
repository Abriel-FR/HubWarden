using HubWarden.Presentation.Disk;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HubWarden.App.Views;

/// <summary>"Tidy up" part of the Storage tab.</summary>
public sealed partial class TidyView : UserControl
{
    private TidyViewModel _viewModel = null!;

    public TidyView()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel.PickFolderAsync = DiskPage.PickFolderAsync;
        Unloaded += (_, _) => ViewModel.PickFolderAsync = null;
    }

    /// <summary>Set by the page before the view is shown.</summary>
    public TidyViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    public void OnShown() => _ = ViewModel.ShowAsync(); // handles its own errors

    // The list clears its selection while it is refilled: only a real choice changes the panel.
    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is TidyRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }

    private void OnFileSelected(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectedFile = ((ListView)sender).SelectedItem as TidyFileViewModel;

    // The box has three looks but only two answers: all the files of the row, or none.
    private void OnRowBoxClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TidyRowViewModel row)
        {
            row.Toggle();
        }
    }
}
