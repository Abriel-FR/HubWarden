using System.Diagnostics;
using HubWarden.Presentation.Drivers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>"Drivers" tab. Logic lives in DriversViewModel; this file only handles WinUI-specific bits.</summary>
public sealed partial class DriversPage : Page
{
    public DriversPage() => InitializeComponent();

    public DriversViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ViewModel = (DriversViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        SyncFilterButtons();
        ViewModel.ConfirmInstallAsync = ConfirmInstallAsync;
        ViewModel.ConfirmRollbackAsync = ConfirmRollbackAsync;
        await ViewModel.EnsureLoadedAsync();
        RowList.SelectedItem = ViewModel.SelectedRow;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.ConfirmInstallAsync = null;
        ViewModel.ConfirmRollbackAsync = null;
        base.OnNavigatedFrom(e);
    }

    public static InfoBarSeverity ToSeverity(InstallResultKind kind) => kind switch
    {
        InstallResultKind.Success => InfoBarSeverity.Success,
        InstallResultKind.Warning => InfoBarSeverity.Warning,
        InstallResultKind.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    private async Task<bool> ConfirmRollbackAsync(string deviceName)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Roll back this driver?"),
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = T("{0} goes back to the driver it used before its last update, if Windows kept it.\n\nHubWarden first creates a System Restore point. If that fails, nothing is changed. Windows will ask for administrator permission. The device may flicker or disconnect for a moment.", deviceName),
            },
            PrimaryButtonText = T("Roll back"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<bool> ConfirmInstallAsync(int count)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = N(count, "Install {0} driver update?", "Install {0} driver updates?"),
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = T("HubWarden first creates a System Restore point. If that fails, nothing is installed. Then Windows downloads the drivers from Windows Update (signed by Microsoft) and installs them.\n\nWindows will ask for administrator permission. Some devices may flicker or disconnect for a moment."),
            },
            PrimaryButtonText = T("Install"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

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

    /// <summary>The Problems card takes a column only when it is visible.</summary>
    public static GridLength StarIf(bool visible) => visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

    private void SyncFilterButtons()
    {
        AllFilter.IsChecked = ViewModel.Filter == DriverFilter.All;
        UpToDateFilter.IsChecked = ViewModel.Filter == DriverFilter.UpToDate;
        UpdatesFilter.IsChecked = ViewModel.Filter == DriverFilter.Updates;
        OldFilter.IsChecked = ViewModel.Filter == DriverFilter.Old;
        ProblemsFilter.IsChecked = ViewModel.Filter == DriverFilter.Problems;
        SystemFilter.IsChecked = ViewModel.Filter == DriverFilter.System;
    }

    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RowList.SelectedItem is DriverRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }

    // Device Manager is a Windows tool: it asks for admin rights itself if the user changes something.
    private void OnOpenDeviceManager(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedRow is null)
        {
            return;
        }

        var path = Path.Join(Environment.SystemDirectory, "devmgmt.msc");
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
