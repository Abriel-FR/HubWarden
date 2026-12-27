using System.ComponentModel;
using HubWarden.Core.Logging;
using HubWarden.Modules.Security;
using HubWarden.Presentation.Security;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;

namespace HubWarden.App.Views;

/// <summary>"Security" tab and its Secure Boot guide. Logic lives in SecurityViewModel.</summary>
public sealed partial class SecurityPage : Page
{
    public SecurityPage() => InitializeComponent();

    public SecurityViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ViewModel = (SecurityViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        ViewModel.LaunchAsync = LaunchAsync;
        ViewModel.OpenFileAsync = OpenFileAsync;
        ViewModel.StartPanel = StartPanel;
        ViewModel.PropertyChanged += OnViewModelChanged;
        SyncFilterButtons();
        await ViewModel.EnsureLoadedAsync();
        SyncSelection();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.LaunchAsync = null;
        ViewModel.OpenFileAsync = null;
        ViewModel.StartPanel = null;
        base.OnNavigatedFrom(e);
    }

    public static Visibility Not(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>x:Bind needs the nullable type of CheckBox.IsChecked.</summary>
    public static bool? Tick(bool value) => value;

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SecurityViewModel.SelectedRow) or nameof(SecurityViewModel.Groups))
        {
            SyncSelection();
        }
        else if (e.PropertyName == nameof(SecurityViewModel.IsGuideOpen) && ViewModel.IsGuideOpen)
        {
            // The button that opened the guide is gone: keep the keyboard focus on the page.
            DispatcherQueue.TryEnqueue(() => BackButton.Focus(FocusState.Programmatic));
        }
    }

    // Late, once the grouped list shows the new rows: a filter resets its selection, even when the row stays the same.
    private void SyncSelection() => DispatcherQueue.TryEnqueue(() => RowList.SelectedItem = ViewModel.SelectedRow);

    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RowList.SelectedItem is SecurityRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag })
        {
            ViewModel.FilterCommand.Execute(tag);
        }

        SyncFilterButtons();
    }

    private void SyncFilterButtons()
    {
        AllFilter.IsChecked = ViewModel.Filter == SecurityFilter.All;
        GoodFilter.IsChecked = ViewModel.Filter == SecurityFilter.Good;
        TodoFilter.IsChecked = ViewModel.Filter == SecurityFilter.Todo;
        OptionalFilter.IsChecked = ViewModel.Filter == SecurityFilter.Optional;
    }

    private void OnKeyConfirmed(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Guide is { } guide)
        {
            guide.KeyConfirmed = ((CheckBox)sender).IsChecked == true;
        }
    }

    private void OnOnlyWindowsConfirmed(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Guide is { } guide)
        {
            guide.OnlyWindowsConfirmed = ((CheckBox)sender).IsChecked == true;
        }
    }

    // The address always comes from the fixed list of WindowsScreens.
    private static async Task<bool> LaunchAsync(Uri address) => await Windows.System.Launcher.LaunchUriAsync(address);

    // Only the fixed panels of WindowsScreens, by their full path: never resolved from PATH or the current folder.
    // They open as the user; Windows asks for admin rights itself when a setting is changed there.
    private static bool StartPanel(WindowsPanel panel)
    {
        try
        {
            var file = Path.Join(Environment.SystemDirectory, panel.FileName);
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, panel.Arguments) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            AppLog.Current.Error("security", $"{panel.FileName} not started", e);
            return false;
        }
    }

    // Windows opens the file with the user's own browser: HubWarden starts no process itself.
    private static async Task<bool> OpenFileAsync(string path)
    {
        try
        {
            return await Windows.System.Launcher.LaunchFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Current.Error("security", "guide not opened", e);
            return false;
        }
    }
}
