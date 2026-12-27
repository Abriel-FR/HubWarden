using HubWarden.Presentation.Disk;
using Microsoft.UI.Xaml.Controls;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>"Clean-up" part of the Storage tab.</summary>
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

    private async void OnOpenStorageSettings(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) =>
        await WindowsSettings.OpenAsync("ms-settings:storagesense", XamlRoot);

    private async Task<bool> ConfirmAsync(CleanupQuestion question)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = question.Title,
            Content = question.Text,
            PrimaryButtonText = question.Yes,
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
