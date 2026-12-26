using HubWarden.App.Views;
using HubWarden.Core.Settings;
using HubWarden.Presentation;
using HubWarden.Presentation.Cve;
using HubWarden.Presentation.Disk;
using HubWarden.Presentation.Drivers;
using HubWarden.Presentation.Home;
using HubWarden.Presentation.Registry;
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
    private readonly HomeViewModel _home;
    private readonly SettingsViewModel _settings;
    private bool _updateWatchStarted;

    public MainWindow(ShellViewModel shell, DiskViewModel disk, DriversViewModel drivers, VulnerabilitiesViewModel vulnerabilities, RegistryViewModel registry, HomeViewModel home, SettingsViewModel settings, AppSettingsStore appSettings)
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
        _vulnerabilities = vulnerabilities;
        _shell = shell;
        _disk = disk;
        _drivers = drivers;

        // What a tab finds shows on Home at once, without another refresh.
        _drivers.DriversRead = _home.ApplyDrivers;
        _registry.Analysed = _home.ApplyRegistry;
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
                ColourNavIcons(sender);
            };
            appSettings.Changed += (_, s) => ApplyTheme(root, s.Theme);
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Join(AppContext.BaseDirectory, "Assets", "HubWarden.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800));

        // Home ("PC health") comes first and opens at launch.
        Nav.MenuItems.Add(new NavigationViewItem
        {
            Content = T("Home"),
            Tag = "home",
            Icon = new FontIcon { Glyph = "\uE80F" },
        });

        foreach (var module in _shell.Modules)
        {
            Nav.MenuItems.Add(new NavigationViewItem
            {
                Content = module.Title,
                Tag = module.Id,
                Icon = new FontIcon { Glyph = module.IconGlyph },
            });
        }

        // ST-04: Help sits just above Settings, as on the mockup.
        Nav.FooterMenuItems.Add(new NavigationViewItem
        {
            Content = T("Help"),
            Tag = "help",
            Icon = new FontIcon { Glyph = "\uE897" },
        });

        if (Content is FrameworkElement themed)
        {
            ColourNavIcons(themed);
        }

        SetUpZoom();
        Nav.SelectedItem = Nav.MenuItems[0];
        _drivers.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriversViewModel.UpdateCount))
            {
                UpdateBadge("drivers", _drivers.UpdateCount);
            }
        };
    }

    // The default Settings label follows Windows, not the language chosen in HubWarden.
    private void OnNavLoaded(object sender, RoutedEventArgs e)
    {
        if (Nav.SettingsItem is NavigationViewItem settings)
        {
            settings.Content = T("Settings");
        }

        // S-07: a dot on Settings when "Check now" finds a new HubWarden version (no automatic check: client rule).
        if (_updateWatchStarted)
        {
            return;
        }

        _updateWatchStarted = true;
        _settings.UpdateFound += (_, _) =>
        {
            if (Nav.SettingsItem is NavigationViewItem item)
            {
                item.InfoBadge = new InfoBadge();
            }
        };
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
        if (zoom == _zoom)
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

    // Menu icons in the brand Azur and a bit larger, as asked after the first test on a real PC.
    private void ColourNavIcons(FrameworkElement root)
    {
        var key = root.ActualTheme == ElementTheme.Light ? "Light" : "Default";
        var brush = Application.Current.Resources.MergedDictionaries
            .Prepend(Application.Current.Resources)
            .Select(d => d.ThemeDictionaries.TryGetValue(key, out var theme) && theme is ResourceDictionary t && t.TryGetValue("HwBrandBrush", out var value)
                ? value as Microsoft.UI.Xaml.Media.Brush
                : null)
            .FirstOrDefault(b => b is not null);
        foreach (var item in Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>())
        {
            if (item.Icon is FontIcon icon)
            {
                icon.FontSize = 18;
                if (brush is not null)
                {
                    icon.Foreground = brush;
                }
            }
        }
    }

    // Counter next to a tab (e.g. driver updates found). Nothing shown at zero.
    private void UpdateBadge(string moduleId, int count)
    {
        var item = Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag is string id && id == moduleId);
        if (item is not null)
        {
            item.InfoBadge = count > 0 ? new InfoBadge { Value = count } : null;
        }
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var transition = new EntranceNavigationTransitionInfo();
        if (args.IsSettingsSelected)
        {
            ContentFrame.Navigate(typeof(SettingsPage), null, transition);
            return;
        }

        // Tabs with their own page; the others use the generic ModulePage.
        if (args.SelectedItemContainer?.Tag is "home")
        {
            ContentFrame.Navigate(typeof(HomePage), _home, transition);
            return;
        }

        if (args.SelectedItemContainer?.Tag is "help")
        {
            ContentFrame.Navigate(typeof(HelpPage), null, transition);
            return;
        }

        if (args.SelectedItemContainer?.Tag is "disk")
        {
            ContentFrame.Navigate(typeof(DiskPage), _disk, transition);
            return;
        }

        if (args.SelectedItemContainer?.Tag is "drivers")
        {
            ContentFrame.Navigate(typeof(DriversPage), _drivers, transition);
            return;
        }

        if (args.SelectedItemContainer?.Tag is "cve")
        {
            ContentFrame.Navigate(typeof(VulnerabilitiesPage), _vulnerabilities, transition);
            return;
        }

        if (args.SelectedItemContainer?.Tag is "registry")
        {
            ContentFrame.Navigate(typeof(RegistryPage), _registry, transition);
            return;
        }

        if (args.SelectedItemContainer?.Tag is string id && _shell.Find(id) is { } module)
        {
            ContentFrame.Navigate(typeof(ModulePage), module, transition);
        }
    }

    // Health dot next to each tab (docs/design.md), from the home page score. A counter badge wins over the dot.
    private void UpdateHealthDots()
    {
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag is not string id || (item.InfoBadge is { Value: > 0 }))
            {
                continue;
            }

            item.InfoBadge = _home.TabKinds.TryGetValue(id, out var kind) && kind is "Warning" or "Critical"
                ? new InfoBadge
                {
                    Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[kind == "Critical" ? "HwStatusCriticalBrush" : "HwStatusWarningBrush"],
                }
                : null;
        }
    }

    /// <summary>Selects a tab from a link (home page cards).</summary>
    private void SelectTab(string id)
    {
        var item = Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag is string tag && tag == id);
        if (item is not null)
        {
            Nav.SelectedItem = item;
        }
    }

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
