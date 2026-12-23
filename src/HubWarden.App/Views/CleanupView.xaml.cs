using HubWarden.Presentation.Disk;
using Microsoft.UI.Xaml.Controls;

namespace HubWarden.App.Views;

/// <summary>"Clean-up" part of the Disk tab.</summary>
public sealed partial class CleanupView : UserControl
{
    private CleanupViewModel _viewModel = null!;

    public CleanupView()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel.ConfirmAsync = ConfirmAsync;
        Unloaded += (_, _) => ViewModel.ConfirmAsync = null;
    }

    /// <summary>Set by the page before the view is shown.</summary>
    public CleanupViewModel ViewModel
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
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is CleanupRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }

    private async Task<bool> ConfirmAsync(string details)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Move these files to the Recycle Bin?",
            Content = details,
            PrimaryButtonText = "Move to Recycle Bin",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
