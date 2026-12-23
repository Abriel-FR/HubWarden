using HubWarden.Core.Elevation;
using HubWarden.Core.Files;
using HubWarden.Core.Health;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Core.Network;
using HubWarden.Core.Restore;
using HubWarden.Core.Settings;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Drivers;
using HubWarden.Modules.Registry;
using HubWarden.Platform;
using HubWarden.Presentation;
using HubWarden.Presentation.Updates;
using HubWarden.Presentation.Cve;
using HubWarden.Presentation.Disk;
using HubWarden.Presentation.Drivers;
using HubWarden.Presentation.Home;
using HubWarden.Presentation.Registry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace HubWarden.App;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject);
        UnhandledException += (_, e) => CrashLog.Write(e.Exception);
        InitializeComponent();
        DebugSettings.XamlResourceReferenceFailed += (_, e) => CrashLog.Write($"XAML resource reference failed: {e.Message}");
        DebugSettings.BindingFailed += (_, e) => CrashLog.Write($"Binding failed: {e.Message}");
        Services = ConfigureServices();
        AppLog.Start(AppLog.DefaultFolder, TimeProvider.System, SettingsViewModel.Version);

        // ST-02: every download checks Offline mode and the site list, and is written to a local log.
        var settings = Services.GetRequiredService<AppSettingsStore>();
        NetworkPolicy.IsOffline = () => settings.Current.OfflineMode;
        NetworkPolicy.LogPath = SettingsViewModel.DownloadLogPath;
    }

    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = Services.GetRequiredService<MainWindow>();
        // Normal exit removes the session file; without it the next start knows the app was killed.
        _window.Closed += (_, _) => AppLog.Current.Stop();
        _window.Activate();
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);

        // One line per tab. Modules are registered statically on purpose (no plugin loading).
        services.AddSingleton<RegistryModule>();
        services.AddSingleton<IFeatureModule>(sp => sp.GetRequiredService<RegistryModule>());
        services.AddSingleton<DiskModule>();
        services.AddSingleton<IFeatureModule>(sp => sp.GetRequiredService<DiskModule>());
        services.AddSingleton<DriversModule>();
        services.AddSingleton<IFeatureModule>(sp => sp.GetRequiredService<DriversModule>());
        services.AddSingleton<CveModule>();
        services.AddSingleton<IFeatureModule>(sp => sp.GetRequiredService<CveModule>());

        services.AddSingleton<IElevationService, ElevationService>();
        services.AddSingleton<IRestorePointService, RestorePointService>();
        services.AddSingleton<IShellFileService, ShellFileService>();
        services.AddSingleton<IRecycleBinService, RecycleBinService>();
        services.AddSingleton<ISystemInfo, SystemInfo>();
        services.AddSingleton<IDriveHealthReader, DriveHealthReader>();

        services.AddSingleton(_ => new AppSettingsStore(AppSettingsStore.DefaultPath));
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton(_ => new AppUpdateService(AppUpdateService.CreateHttpClient(), AppUpdateService.DefaultFolder));
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<CleanupViewModel>();
        services.AddSingleton<DiskViewModel>();
        services.AddSingleton<DriversViewModel>();
        services.AddSingleton<VulnerabilitiesViewModel>();
        services.AddSingleton<RegistryViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<MainWindow>();
        return services.BuildServiceProvider();
    }
}
