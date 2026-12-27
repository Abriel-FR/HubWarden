using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Health;
using HubWarden.Core.Logging;
using HubWarden.Modules.Security;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Security;

public enum SecurityFilter
{
    All,
    Good,
    Todo,
    Optional,
}

/// <summary>"Security" tab: the state of each Windows protection, explained. Never changes a setting.</summary>
public sealed class SecurityViewModel : ObservableObject
{
    private readonly ISystemInfo _system;
    private readonly TimeProvider _clock;
    private readonly string _guidePath;
    private List<SecurityRowViewModel> _all = [];
    private IReadOnlyList<SecurityRowGroup> _groups = [];
    private SecurityFilter _filter;
    private SecurityRowViewModel? _selectedRow;
    private SecureBootGuideViewModel? _guide;
    private string _summary = T("Not checked yet");
    private string _error = string.Empty;
    private bool _isBusy;
    private bool _isLoaded;

    public SecurityViewModel(SecurityModule module, ISystemInfo system, TimeProvider clock)
        : this(system, clock, SecureBootGuideDocument.DefaultPath)
    {
        ArgumentNullException.ThrowIfNull(module);
        Title = module.Title;
        Description = module.Description;
    }

    public SecurityViewModel(ISystemInfo system, TimeProvider clock, string guidePath)
    {
        _system = system;
        _clock = clock;
        _guidePath = guidePath;
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => !IsBusy);
        FilterCommand = new RelayCommand<string>(f =>
        {
            if (Enum.TryParse<SecurityFilter>(f, out var filter))
            {
                // The cards are the filters: clicking the active one goes back to "All".
                Filter = filter == Filter ? SecurityFilter.All : filter;
            }
        });
        ActCommand = new AsyncRelayCommand(ActAsync);
        CloseGuideCommand = new AsyncRelayCommand(CloseGuideAsync);
        OpenRecoveryCommand = new AsyncRelayCommand(() => Guide is { CanOpen: true } ? OpenAsync(WindowsScreen.Recovery) : Task.CompletedTask);
        OpenRecoveryKeyCommand = new AsyncRelayCommand(() => OpenAsync(WindowsScreen.RecoveryKeyPage));
        OpenSecureBootPageCommand = new AsyncRelayCommand(() => OpenAsync(WindowsScreen.SecureBootPage));
        OpenWindowsSecurityCommand = new AsyncRelayCommand(() => OpenAsync(WindowsScreen.WindowsSecurity));
        PrintGuideCommand = new AsyncRelayCommand(PrintGuideAsync);
    }

    public string Title { get; } = T("Security");

    public string Description { get; } = T("HubWarden reads and explains, you change the settings in Windows.");

    /// <summary>Reads the protections again (read-only, no admin rights, no network).</summary>
    public IAsyncRelayCommand CheckCommand { get; }

    public IRelayCommand<string> FilterCommand { get; }

    /// <summary>Button of the detail panel: opens the Windows screen of the selected row, or the Secure Boot guide.</summary>
    public IAsyncRelayCommand ActCommand { get; }

    /// <summary>Back to the list, read again: the setting may have changed.</summary>
    public IAsyncRelayCommand CloseGuideCommand { get; }

    public IAsyncRelayCommand OpenRecoveryCommand { get; }

    public IAsyncRelayCommand OpenRecoveryKeyCommand { get; }

    public IAsyncRelayCommand OpenSecureBootPageCommand { get; }

    public IAsyncRelayCommand OpenWindowsSecurityCommand { get; }

    /// <summary>Opens the guide in the browser, to print it: the BIOS hides Windows.</summary>
    public IAsyncRelayCommand PrintGuideCommand { get; }

    /// <summary>Called after each reading, so the home page shows the same states. Wired by the window.</summary>
    public Action<IReadOnlyList<SecurityCheck>>? Checked { get; set; }

    /// <summary>Asks Windows to open one address of <see cref="WindowsScreens"/>; set by the view.</summary>
    public Func<Uri, Task<bool>>? LaunchAsync { get; set; }

    /// <summary>Starts one panel of <see cref="WindowsScreens"/>; set by the view.</summary>
    public Func<WindowsPanel, bool>? StartPanel { get; set; }

    /// <summary>Opens a file with the default browser; set by the view.</summary>
    public Func<string, Task<bool>>? OpenFileAsync { get; set; }

    public IReadOnlyList<SecurityRowGroup> Groups
    {
        get => _groups;
        private set => SetProperty(ref _groups, value);
    }

    public int TotalCount => _all.Count;

    public int GoodCount => _all.Count(r => r.Check.State == SecurityState.Good);

    public int TodoCount => _all.Count(r => r.IsTodo);

    public int OptionalCount => _all.Count(r => r.IsOptional);

    /// <summary>Red as soon as one protection is off, like the dot of the tab.</summary>
    public bool HasCritical => _all.Any(r => r.Check.State == SecurityState.Off);

    public SecurityFilter Filter
    {
        get => _filter;
        private set
        {
            if (SetProperty(ref _filter, value))
            {
                ApplyFilter();
            }
        }
    }

    public SecurityRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => SelectedRow is not null;

    public SecureBootGuideViewModel? Guide
    {
        get => _guide;
        private set
        {
            if (SetProperty(ref _guide, value))
            {
                OnPropertyChanged(nameof(IsGuideOpen));
            }
        }
    }

    public bool IsGuideOpen => Guide is not null;

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => Error.Length > 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CheckCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public Task EnsureLoadedAsync() => _isLoaded ? Task.CompletedTask : CheckCommand.ExecuteAsync(null);

    private async Task CheckAsync()
    {
        IsBusy = true;
        Error = string.Empty;
        try
        {
            var checks = await Task.Run(_system.ReadSecurity).ConfigureAwait(true);
            _all = checks.Select(c => new SecurityRowViewModel(c)).ToList();
            _isLoaded = true;
            Summary = T("Checked at {0:t}. Read-only, nothing was changed.", _clock.GetLocalNow());
            ApplyFilter();
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(GoodCount));
            OnPropertyChanged(nameof(TodoCount));
            OnPropertyChanged(nameof(OptionalCount));
            OnPropertyChanged(nameof(HasCritical));
            Checked?.Invoke(checks);
        }
#pragma warning disable CA1031 // Shown in the page instead of crashing the app.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("security", "check failed", e);
            Error = T("Windows did not answer: {0}", e.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        var selected = SelectedRow?.Check.Id;
        var shown = _all.Where(r => Filter switch
        {
            SecurityFilter.Good => r.Check.State == SecurityState.Good,
            SecurityFilter.Todo => r.IsTodo,
            SecurityFilter.Optional => r.IsOptional,
            _ => true,
        }).ToList();
        Groups = shown.GroupBy(r => r.Advice.Group).OrderBy(g => g.Key).Select(g => new SecurityRowGroup(NameOf(g.Key), g)).ToList();

        // Keep the row the user was reading; otherwise start with what needs attention.
        SelectedRow = shown.FirstOrDefault(r => r.Check.Id == selected) ?? shown.FirstOrDefault(r => r.IsTodo) ?? shown.FirstOrDefault();
    }

    private static string NameOf(SecurityGroup group) => group switch
    {
        SecurityGroup.Startup => T("Startup"),
        SecurityGroup.Protection => T("Protection"),
        _ => T("Exposure"),
    };

    private async Task ActAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        if (row.Advice.OpensGuide)
        {
            Guide = new SecureBootGuideViewModel(await Task.Run(_system.ReadSecureBootSetup).ConfigureAwait(true));
            return;
        }

        await OpenAsync(row.Advice.Screen).ConfigureAwait(true);
    }

    private Task CloseGuideAsync()
    {
        Guide = null;
        return CheckCommand.ExecuteAsync(null);
    }

    private async Task OpenAsync(WindowsScreen screen)
    {
        AppLog.Current.Info("security", $"open {screen}");
        var opened = WindowsScreens.PanelOf(screen) is { } panel ? StartPanel?.Invoke(panel)
            : WindowsScreens.AddressOf(screen) is { } address && LaunchAsync is not null ? await LaunchAsync(address).ConfigureAwait(true)
            : null;
        Error = opened != false ? string.Empty : T("Windows could not open this page.");
    }

    private async Task PrintGuideAsync()
    {
        if (Guide is not { } guide || OpenFileAsync is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_guidePath)!);
            await File.WriteAllTextAsync(_guidePath, SecureBootGuideDocument.Build(guide)).ConfigureAwait(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Current.Error("security", "guide not saved", e);
            Error = T("The guide could not be saved: {0}", e.Message);
            return;
        }

        Error = await OpenFileAsync(_guidePath).ConfigureAwait(true) ? string.Empty : T("Saved to {0}. Open it with your browser.", _guidePath);
    }
}
