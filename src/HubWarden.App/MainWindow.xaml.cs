using HubWarden.App.Controls;
using HubWarden.App.Views;
using HubWarden.Core.Settings;
using HubWarden.Presentation;
using HubWarden.Presentation.Cve;
using HubWarden.Presentation.Disk;
using HubWarden.Presentation.Drivers;
using HubWarden.Presentation.Home;
using HubWarden.Presentation.Registry;
using HubWarden.Presentation.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using static HubWarden.Core.Localization.L10n;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace HubWarden.App;

public sealed partial class MainWindow : Microsoft.UI.Xaml.Window
{
    private readonly ShellViewModel _shell;
    private readonly DiskViewModel _disk;
    private readonly DriversViewModel _drivers;
    private readonly VulnerabilitiesViewModel _vulnerabilities;
    private readonly RegistryViewModel _registry;
    private readonly SecurityViewModel _security;
    private readonly HomeViewModel _home;
    private readonly SettingsViewModel _settings;

    public MainWindow(ShellViewModel shell, DiskViewModel disk, DriversViewModel drivers, VulnerabilitiesViewModel vulnerabilities, RegistryViewModel registry, SecurityViewModel security, HomeViewModel home, SettingsViewModel settings, AppSettingsStore appSettings)
    {
        _settings = settings;
        _home = home;
        _home.Navigate = SelectTab;
        _home.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(HomeViewModel.TabKinds))
            {
                UpdateHealthDots();
            }
        };
        _registry = registry;
        _security = security;
        _vulnerabilities = vulnerabilities;
        _shell = shell;
        _disk = disk;
        _drivers = drivers;

        // What a tab finds shows on Home at once, without another refresh.
        _drivers.DriversRead = _home.ApplyDrivers;
        _registry.Analysed = _home.ApplyRegistry;
        _security.Checked = _home.ApplySecurity;
        _vulnerabilities.Compared = _home.ApplyVulnerabilities;
        InitializeComponent();

        Title = "HubWarden";
        if (Content is FrameworkElement root)
        {
            ApplyTheme(root, appSettings.Current.Theme);
            UpdateAppIcon(root.ActualTheme);
            UpdateCaptionButtons(root.ActualTheme);
            root.ActualThemeChanged += (sender, _) =>
            {
                UpdateAppIcon(sender.ActualTheme);
                UpdateCaptionButtons(sender.ActualTheme);
            };
            appSettings.Changed += (_, s) => ApplyTheme(root, s.Theme);
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Join(AppContext.BaseDirectory, "Assets", "HubWarden.ico"));
        OpenAtComfortableSize();

        // Home ("PC health") comes first and opens at launch.
        Nav.Items.Add(new NavEntry("home", T("Home"), "\uE80F"));
        foreach (var module in _shell.Modules)
        {
            Nav.Items.Add(new NavEntry(module.Id, module.Title, module.IconGlyph));
        }

        Nav.FooterItems.Add(new NavEntry("help", T("Help"), "\uE897"));
        Nav.FooterItems.Add(new NavEntry("settings", T("Settings"), "\uE713"));

        // S-07: a dot on Settings when "Check now" finds a new HubWarden version (no automatic check: client rule).
        _settings.UpdateFound += (_, _) => Nav.Find("settings")?.DotKind = "Brand";

        SetUpZoom();
        Nav.Select("home");
        _drivers.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriversViewModel.UpdateCount))
            {
                UpdateBadge("drivers", _drivers.UpdateCount);
            }
        };
    }

    // 1360 x 880 at any display scale, never more than the free part of the screen.
    private void OpenAtComfortableSize()
    {
        var scale = HubWarden.Platform.DisplayScale.Of(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = (int)Math.Min(1360 * scale, screen.Width * 0.94);
        var height = (int)Math.Min(880 * scale, screen.Height * 0.94);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            screen.X + ((screen.Width - width) / 2), screen.Y + ((screen.Height - height) / 2), width, height));
    }

    private double _zoom = 1;
    private DispatcherQueueTimer? _zoomBadgeTimer;

    private void SetUpZoom()
    {
        _zoom = ZoomLevel.Load(ZoomLevel.DefaultPath);
        if (Content is UIElement root)
        {
            void Add(VirtualKey key, Action action)
            {
                var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
                accelerator.Invoked += (_, e) =>
                {
                    action();
                    e.Handled = true;
                };
                root.KeyboardAccelerators.Add(accelerator);
            }

            const VirtualKey plus = (VirtualKey)0xBB;  // "=/+" key of the main keyboard
            const VirtualKey minus = (VirtualKey)0xBD; // "-" key of the main keyboard
            Add(plus, () => SetZoom(ZoomLevel.In(_zoom)));
            Add(VirtualKey.Add, () => SetZoom(ZoomLevel.In(_zoom)));
            Add(minus, () => SetZoom(ZoomLevel.Out(_zoom)));
            Add(VirtualKey.Subtract, () => SetZoom(ZoomLevel.Out(_zoom)));
            Add(VirtualKey.Number0, () => SetZoom(1));
            Add(VirtualKey.NumberPad0, () => SetZoom(1));
            root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        }

        ZoomHost.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnZoomWheel), handledEventsToo: true);
        ApplyZoom();
    }

    private void OnZoomWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            return;
        }

        var delta = e.GetCurrentPoint(ZoomHost).Properties.MouseWheelDelta;
        SetZoom(delta > 0 ? ZoomLevel.In(_zoom) : ZoomLevel.Out(_zoom));
        e.Handled = true;
    }

    private void SetZoom(double zoom)
    {
        zoom = ZoomLevel.Clamp(zoom);
        if (Math.Abs(zoom - _zoom) < 0.001)
        {
            ShowZoomBadge();
            return;
        }

        _zoom = zoom;
        ApplyZoom();
        ZoomLevel.Save(ZoomLevel.DefaultPath, _zoom);
        ShowZoomBadge();
    }

    private void OnZoomHostSizeChanged(object sender, SizeChangedEventArgs e) => ApplyZoom();

    private void ApplyZoom()
    {
        ZoomTransform.ScaleX = ZoomTransform.ScaleY = _zoom;
        if (ZoomHost.ActualWidth > 0)
        {
            ContentFrame.Width = ZoomHost.ActualWidth / _zoom;
            ContentFrame.Height = ZoomHost.ActualHeight / _zoom;
        }
    }

    private void ShowZoomBadge()
    {
        ZoomText.Text = ZoomLevel.Label(_zoom);
        ZoomBadge.Visibility = Visibility.Visible;
        _zoomBadgeTimer ??= CreateBadgeTimer();
        _zoomBadgeTimer.Stop();
        _zoomBadgeTimer.Start();
    }

    private DispatcherQueueTimer CreateBadgeTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1.5);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => ZoomBadge.Visibility = Visibility.Collapsed;
        return timer;
    }

    // Counter next to a tab (e.g. driver updates found). Nothing shown at zero.
    private void UpdateBadge(string moduleId, int count) => Nav.Find(moduleId)?.Count = count;

    // Tabs with their own page; the others use the generic ModulePage.
    private void OnSelectionChanged(object? sender, NavEntry entry)
    {
        (Type Page, object? Parameter) target = entry.Id switch
        {
            "home" => (typeof(HomePage), _home),
            "disk" => (typeof(DiskPage), _disk),
            "drivers" => (typeof(DriversPage), _drivers),
            "cve" => (typeof(VulnerabilitiesPage), _vulnerabilities),
            "registry" => (typeof(RegistryPage), _registry),
            "security" => (typeof(SecurityPage), _security),
            "help" => (typeof(HelpPage), null),
            "settings" => (typeof(SettingsPage), null),
            _ => (typeof(ModulePage), _shell.Find(entry.Id)),
        };
        ContentFrame.Navigate(target.Page, target.Parameter, new EntranceNavigationTransitionInfo());
    }

    // Health dot next to each tab (docs/design.md), from the home page score. A counter badge wins over the dot.
    private void UpdateHealthDots()
    {
        foreach (var entry in Nav.Items)
        {
            entry.DotKind = _home.TabKinds.TryGetValue(entry.Id, out var kind) && kind is "Warning" or "Critical" ? kind : string.Empty;
        }
    }

    /// <summary>Selects a tab from a link (home page cards).</summary>
    private void SelectTab(string id) => Nav.Select(id);

    // ST-01: "System" follows Windows; Light or Dark force the whole window.
    private static void ApplyTheme(FrameworkElement root, AppTheme theme) => root.RequestedTheme = theme switch
    {
        AppTheme.Light => ElementTheme.Light,
        AppTheme.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    // The caption buttons (minimise, maximise, close) are drawn by Windows and do not follow RequestedTheme.
    private void UpdateCaptionButtons(ElementTheme theme)
    {
        var bar = AppWindow.TitleBar;
        var light = theme == ElementTheme.Light;
        bar.ButtonForegroundColor = light ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White;
        bar.ButtonHoverForegroundColor = bar.ButtonForegroundColor;
        bar.ButtonHoverBackgroundColor = light ? Windows.UI.Color.FromArgb(0x18, 0, 0, 0) : Windows.UI.Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF);
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
    }

    // Title bar logo follows the app theme (Ice White eye on dark, Graphite eye on light).
    private void UpdateAppIcon(ElementTheme theme)
    {
        var file = theme == ElementTheme.Light ? "HubWarden-light.png" : "HubWarden-dark.png";
        AppIcon.Source = new BitmapImage(new Uri(Path.Join(AppContext.BaseDirectory, "Assets", file)));
    }
}
