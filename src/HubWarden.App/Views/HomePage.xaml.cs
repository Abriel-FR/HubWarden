using System.ComponentModel;
using HubWarden.Core.Logging;
using HubWarden.Presentation.Home;
using HubWarden.Presentation.Report;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>Home page ("PC health"). Logic lives in HomeViewModel.</summary>
public sealed partial class HomePage : Page, INotifyPropertyChanged
{
    private DispatcherQueueTimer? _loadTimer;
    private bool _reading;

    public HomePage()
    {
        InitializeComponent();
        Unloaded += (_, _) => _loadTimer?.Stop();
    }

    public HomeViewModel ViewModel { get; private set; } = null!;

    /// <summary>Area whose row is under the pointer or has the focus: the ring brings it out. Null = the whole PC.</summary>
    public HomeArea? Highlighted
    {
        get;
        private set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Highlighted)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static string ChipScore(string score, HomeArea? area) => area?.ScoreText ?? score;

    public static string ChipState(string state, HomeArea? area) => area?.State ?? state;

    public static string ChipKind(string kind, HomeArea? area) => area?.Kind ?? kind;

    public static string ChipCaption(HomeArea? area) => area?.Name ?? T("out of 100");

    private void OnAreaEntered(object sender, RoutedEventArgs e) => Highlighted = (sender as FrameworkElement)?.Tag as HomeArea;

    private void OnAreaLeft(object sender, RoutedEventArgs e) => Highlighted = null;

    private void OnAreaClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: HomeArea area })
        {
            Open(area.Id == "security" ? HealthScore.WindowsSecurity : area.Id);
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ViewModel = (HomeViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        StartLoadTimer();
        ViewModel.ChooseReportAsync = ChooseReportAsync;
        ViewModel.PickReportPathAsync = PickReportPathAsync;
        ViewModel.OpenReportAsync = OpenReportAsync;
        await ViewModel.EnsureLoadedAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _loadTimer?.Stop();
        ViewModel.ChooseReportAsync = null;
        ViewModel.PickReportPathAsync = null;
        ViewModel.OpenReportAsync = null;
        base.OnNavigatedFrom(e);
    }

    // Processor and graphics load, every 2 s while this page is on screen only (no background work).
    private void StartLoadTimer()
    {
        _loadTimer ??= DispatcherQueue.CreateTimer();
        _loadTimer.Interval = TimeSpan.FromSeconds(2);
        _loadTimer.Tick -= OnLoadTick;
        _loadTimer.Tick += OnLoadTick;
        _loadTimer.Start();
        OnLoadTick(_loadTimer, null);
    }

    private async void OnLoadTick(DispatcherQueueTimer sender, object? args)
    {
        if (_reading)
        {
            return;
        }

        _reading = true;
        try
        {
            var load = await Task.Run(ViewModel.ReadLoad);
            ViewModel.ApplyLoad(load);
        }
        finally
        {
            _reading = false;
        }
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tab })
        {
            Open(tab);
        }
    }

    private void Open(string tab)
    {
        if (tab == HealthScore.WindowsSecurity)
        {
            OnOpenWindowsSecurity(this, new RoutedEventArgs());
            return;
        }

        ViewModel.OpenTabCommand.Execute(tab);
    }

    // Opens Windows' own Security app (built-in URI scheme, nothing to download).
    private async void OnOpenWindowsSecurity(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("windowsdefender:"));

    // Wide = areas, ring and actions side by side, Medium = actions under, Narrow = one column (widths in page pixels).
    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e) =>
        VisualStateManager.GoToState(this, StateFor(e.NewSize.Width), false);

    /// <summary>Layout by page width in view pixels (so zooming out to 50 % doubles it).</summary>
    internal static string StateFor(double width) =>
        width >= 1500 ? "UltraWide" : width >= 1040 ? "Wide" : width >= 700 ? "Medium" : "Narrow";

    // Without this, the next refresh would show the closed message again.
    private void OnExportInfoClosed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.ClearExportMessage();

    public static InfoBarSeverity ToSeverity(bool succeeded) => succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Error;

    private async Task<ReportAudience?> ChooseReportAsync()
    {
        static RadioButton Choice(string title, string text)
        {
            var button = new RadioButton
            {
                VerticalContentAlignment = VerticalAlignment.Top,
                Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 },
                    },
                },
            };

            // Screen readers cannot build a name from a panel.
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetHelpText(button, text);
            return button;
        }

        var choices = new RadioButtons();
        choices.Items.Add(Choice(T("Complete, for me"), T("Every detail: name of the PC, programs to update, devices in error, largest folders.")));
        choices.Items.Add(Choice(T("To share"), T("No name of the PC, a program, a device or a folder. For a forum, or a repairer you do not know.")));
        choices.SelectedIndex = 0;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Export the health report"),
            Content = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    choices,
                    new TextBlock { Text = T("The file opens in your browser, where you can print it or save it as a PDF. Nothing is sent."), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 },
                },
            },
            PrimaryButtonText = T("Save..."),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() != ContentDialogResult.Primary ? null
            : choices.SelectedIndex == 1 ? ReportAudience.Sharing
            : ReportAudience.Owner;
    }

    private static async Task<string?> PickReportPathAsync(string suggestedName)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add(T("Web page (HTML)"), [".html"]);

        // Unpackaged app: the picker must be told which window owns it.
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.Services.GetRequiredService<MainWindow>());
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    // Windows opens the file with the user's own browser: HubWarden starts no process itself.
    private static async Task<bool> OpenReportAsync(string path)
    {
        try
        {
            return await Windows.System.Launcher.LaunchFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(path));
        }
        // The report is saved: not opening it is not an error for the user.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Current.Error("home", "report not opened", e);
            return false;
        }
    }

    public static Visibility Not(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
