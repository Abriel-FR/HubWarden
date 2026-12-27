using HubWarden.Presentation.Cve;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>"Vulnerabilities" tab. Logic lives in VulnerabilitiesViewModel; this file only handles WinUI-specific bits.</summary>
public sealed partial class VulnerabilitiesPage : Page
{
    public VulnerabilitiesPage() => InitializeComponent();

    public VulnerabilitiesViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ViewModel = (VulnerabilitiesViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        SyncFilterButtons();
        ViewModel.ConfirmUpdateAsync = ConfirmUpdateAsync;
        await ViewModel.EnsureLoadedAsync();
        RowList.SelectedItem = ViewModel.SelectedRow;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.ConfirmUpdateAsync = null;
        base.OnNavigatedFrom(e);
    }

    public static InfoBarSeverity ToSeverity(bool succeeded) => succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning;

    private async Task<bool> ConfirmUpdateAsync(string name)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Update {0}?", name),
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = T("HubWarden first creates a System Restore point (Windows asks for administrator permission). If that fails, nothing is changed.\n\nThen winget, the package manager built into Windows, installs the latest version from its official catalogue. The installer may ask for permission too. Close the program before you continue."),
            },
            PrimaryButtonText = T("Update"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>The "exploited" card takes a column only when it is visible.</summary>
    public static GridLength StarIf(bool visible) => visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag })
        {
            // Clicking the active card goes back to "All" (handled by the view model).
            ViewModel.FilterCommand.Execute(tag);
        }

        // Cards behave like radio buttons: exactly one stays on.
        SyncFilterButtons();
        RowList.SelectedItem = ViewModel.SelectedRow;
    }

    private void SyncFilterButtons()
    {
        AllFilter.IsChecked = ViewModel.Filter == VulnerabilityFilter.All;
        VulnerableFilter.IsChecked = ViewModel.Filter == VulnerabilityFilter.Vulnerable;
        ExploitedFilter.IsChecked = ViewModel.Filter == VulnerabilityFilter.Exploited;
        ToCheckFilter.IsChecked = ViewModel.Filter == VulnerabilityFilter.ToCheck;
    }

    private async void OnOpenInstalledApps(object sender, RoutedEventArgs e) =>
        await WindowsSettings.OpenAsync("ms-settings:appsfeatures", XamlRoot);

    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RowList.SelectedItem is SoftwareRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }
}
