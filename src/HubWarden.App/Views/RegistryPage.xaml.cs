using System.Globalization;
using HubWarden.Modules.Registry;
using HubWarden.Presentation.Registry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>"Registry" tab. Logic lives in RegistryViewModel; this file only handles WinUI-specific bits.</summary>
public sealed partial class RegistryPage : Page
{
    public RegistryPage() => InitializeComponent();

    public RegistryViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ViewModel = (RegistryViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        SyncFilterButtons();
        ViewModel.ConfirmFixAsync = ConfirmFixAsync;
        ViewModel.ConfirmRestoreAsync = ConfirmRestoreAsync;
        await ViewModel.EnsureLoadedAsync();
        RowList.SelectedItem = ViewModel.SelectedRow;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.ConfirmFixAsync = null;
        ViewModel.ConfirmRestoreAsync = null;
        base.OnNavigatedFrom(e);
    }

    public static InfoBarSeverity ToSeverity(FixResultKind kind) => kind switch
    {
        FixResultKind.Success => InfoBarSeverity.Success,
        FixResultKind.Warning => InfoBarSeverity.Warning,
        FixResultKind.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    private async Task<bool> ConfirmFixAsync(int count, int toCheck)
    {
        var text = T("HubWarden first creates a System Restore point. If that fails, nothing is changed. Then it saves a backup of the entries and removes them.\n\nWindows will ask for administrator permission.");
        if (toCheck > 0)
        {
            text += toCheck == 1
                ? "\n\n" + T("1 of them is marked \"To check\": make sure you no longer need it.")
                : "\n\n" + T("{0} of them are marked \"To check\": make sure you no longer need them.", toCheck);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = N(count, T("Remove {0} registry entry?"), T("Remove {0} registry entries?")),
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = text },
            PrimaryButtonText = T("Remove"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    // Backups list: pick one, then confirm. Restoring goes through the elevated helper (restore point first).
    private async void OnBackupsClick(object sender, RoutedEventArgs e)
    {
        ViewModel.LoadBackups();
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            MaxHeight = 320,
            ItemsSource = ViewModel.Backups
                .Select(b => $"{b.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)} · {b.Title}")
                .ToList(),
        };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = ViewModel.HasBackups
                ? T("HubWarden saves a backup before each clean-up. Choose one to put its entries back.")
                : T("No backup yet. HubWarden saves one automatically before each clean-up."),
        });
        if (ViewModel.HasBackups)
        {
            content.Children.Add(list);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Registry backups"),
            Content = content,
            PrimaryButtonText = ViewModel.HasBackups ? T("Restore") : string.Empty,
            CloseButtonText = T("Close"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
        };
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedIndex >= 0;
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && list.SelectedIndex >= 0)
        {
            await ViewModel.RestoreCommand.ExecuteAsync(ViewModel.Backups[list.SelectedIndex]);
        }
    }

    private async Task<bool> ConfirmRestoreAsync(RegistryBackup backup)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Put these entries back?"),
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = T("{0}\n\nHubWarden first creates a System Restore point, then imports the backup. Windows will ask for administrator permission.", backup.Title),
            },
            PrimaryButtonText = T("Restore"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>The "could be hijacked" card takes a column only when it is visible.</summary>
    public static GridLength StarIf(bool visible) => visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag })
        {
            ViewModel.FilterCommand.Execute(tag);
        }

        SyncFilterButtons();
        RowList.SelectedItem = ViewModel.SelectedRow;
    }

    private void SyncFilterButtons()
    {
        AllFilter.IsChecked = ViewModel.Filter == RegistryFilter.All;
        SafeFilter.IsChecked = ViewModel.Filter == RegistryFilter.SafeToRemove;
        ToCheckFilter.IsChecked = ViewModel.Filter == RegistryFilter.ToCheck;
        HijackableFilter.IsChecked = ViewModel.Filter == RegistryFilter.Hijackable;
    }

    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RowList.SelectedItem is RegistryRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }
}
