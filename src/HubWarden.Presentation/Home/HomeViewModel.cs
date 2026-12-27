using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HubWarden.Core.Health;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using HubWarden.Modules.Cve;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Drivers;
using HubWarden.Modules.Registry;
using HubWarden.Presentation.Report;
using HubWarden.Presentation.Security;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Home;

/// <summary>Functions behind each home card, injectable for tests.</summary>
public sealed record HomeChecks(
    Func<CancellationToken, Task<DriverHealth>> Drivers,
    Func<CancellationToken, Task<RegistryHealth>> Registry,
    Func<CancellationToken, Task<VulnerabilityHealth>> Vulnerabilities,
    Func<IProgress<ScanProgress>?, CancellationToken, Task<DiskHealth>> Disk);

/// <summary>
/// Home page: machine summary and the last result of each tab, kept in a local cache so the page opens instantly.
/// "Refresh" runs every check again on this PC only (no network).
/// </summary>
public sealed class HomeViewModel : ObservableObject
{
    private readonly ISystemInfo _system;
    private LiveLoad _load = LiveLoad.Unknown;
    private readonly HomeChecks _checks;
    private readonly string _cachePath;
    private readonly TimeProvider _clock;
    private readonly Func<IReadOnlyList<DriveHealthItem>>? _drives;
    private HealthSnapshot _snapshot = new();
    private MachineInfo? _machine;
    private bool _isRefreshing;
    private string _status = string.Empty;
    private bool _isLoaded;
    private bool _isCacheRead;
    private string _exportMessage = string.Empty;
    private bool _exportSucceeded;
    private readonly string? _folderHistoryPath;
    private IReadOnlyList<DriveFolders> _folderHistory = [];

    public HomeViewModel(ISystemInfo system, TimeProvider clock, IDriveHealthReader drives)
        : this(
            system,
            clock,
            new HomeChecks(
                ct => HomeSources.ReadDriversAsync(clock, ct),
                ct => HomeSources.ReadRegistryAsync(clock, ct),
                ct => HomeSources.ReadVulnerabilitiesAsync(clock, ct),
                (p, ct) => HomeSources.ReadDiskAsync(clock, p, ct)),
            HealthStore.DefaultPath,
            FolderHistory.DefaultPath,
            () => HomeSources.ReadDrives(drives))
    {
    }

    public HomeViewModel(ISystemInfo system, TimeProvider clock, HomeChecks checks, string cachePath, string? folderHistoryPath = null, Func<IReadOnlyList<DriveHealthItem>>? drives = null)
    {
        _drives = drives;
        _folderHistoryPath = folderHistoryPath;
        _system = system;
        _clock = clock;
        _checks = checks;
        _cachePath = cachePath;
        InterruptedMessage = DescribeInterrupted(AppLog.Current.InterruptedActions);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsRefreshing);
        ExportReportCommand = new AsyncRelayCommand(ExportReportAsync, () => HasScore && !IsRefreshing);
        OpenTabCommand = new RelayCommand<string>(id =>
        {
            if (id is not null)
            {
                Navigate?.Invoke(id);
            }
        });
    }

    /// <summary>
    /// Shown once on Home when the previous session was killed during an action (empty otherwise).
    /// A sudden close with HubWarden.exe gone is usually an antivirus quarantine (behaviour detection, unsigned app).
    /// </summary>
    public string InterruptedMessage { get; }

    public bool HasInterruptedSession => InterruptedMessage.Length > 0;

    /// <summary>Nothing when the last session closed normally or was ended while idle (e.g. Windows shut down).</summary>
    public static string DescribeInterrupted(IReadOnlyList<string> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        return actions.Count == 0
            ? string.Empty
            : T(
                "HubWarden was stopped during: {0}. If it closed suddenly or HubWarden.exe disappeared, your antivirus may have quarantined it by mistake: restore it from the antivirus quarantine and add an exception. Check that the action finished, and see Settings > Logs for details.",
                string.Join(", ", actions));
    }

    /// <summary>Runs every local check again (about a minute because of the disk).</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Saves what the page shows as one HTML file, where the user chooses. Off until there is a result.</summary>
    public IAsyncRelayCommand ExportReportCommand { get; }

    /// <summary>Asks who the report is for; null = cancelled. Set by the view.</summary>
    public Func<Task<ReportAudience?>>? ChooseReportAsync { get; set; }

    /// <summary>Asks where to save, from a suggested file name; null = cancelled. Set by the view.</summary>
    public Func<string, Task<string?>>? PickReportPathAsync { get; set; }

    /// <summary>Opens the saved file in the default browser; false when Windows could not. Set by the view.</summary>
    public Func<string, Task<bool>>? OpenReportAsync { get; set; }

    /// <summary>How the last export went; empty when there is nothing to say.</summary>
    public string ExportMessage
    {
        get => _exportMessage;
        private set
        {
            if (SetProperty(ref _exportMessage, value))
            {
                OnPropertyChanged(nameof(HasExportMessage));
            }
        }
    }

    public void ClearExportMessage() => ExportMessage = string.Empty;

    public bool HasExportMessage => ExportMessage.Length > 0;

    public bool ExportSucceeded
    {
        get => _exportSucceeded;
        private set => SetProperty(ref _exportSucceeded, value);
    }

    /// <summary>Opens a tab by id ("disk", "drivers", "cve", "registry"); wired by the window.</summary>
    public IRelayCommand<string> OpenTabCommand { get; }

    public Action<string>? Navigate { get; set; }

    public HealthSnapshot Snapshot
    {
        get => _snapshot;
        private set
        {
            _snapshot = value;
            OnPropertyChanged(string.Empty); // every card reads from it
            ExportReportCommand.NotifyCanExecuteChanged();
        }
    }

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (SetProperty(ref _isRefreshing, value))
            {
                RefreshCommand.NotifyCanExecuteChanged();
                ExportReportCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    // ---- Header and machine card ----

    /// <summary>Null until the page is loaded, or when the summary could not be read.</summary>
    public MachineInfo? Machine => _machine;

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (_machine is not null)
            {
                parts.Add(_machine.ComputerName);
                parts.Add(_machine.OperatingSystem);
            }

            parts.Add(LastCheck is { } last ? T("Last check {0}", Ago(last)) : T("Not checked yet"));
            return string.Join(" · ", parts);
        }
    }

    public string Processor => _machine is null ? "…" : ShortProcessor(_machine.Processor);

    public string ProcessorFull => _machine?.Processor ?? string.Empty;

    public string ProcessorDetail
    {
        get
        {
            var parts = new List<string>();
            if (_load.CpuPercent is { } cpu)
            {
                parts.Add(T("Load {0:0} %", cpu));
            }

            if (_machine is { CpuMhz: > 0 } m)
            {
                parts.Add($"{m.CpuMhz / 1000.0:0.0} GHz");
            }

            if (_machine is { Threads: > 0 } t && parts.Count < 2)
            {
                parts.Add($"{t.Threads} threads");
            }

            return string.Join(" · ", parts);
        }
    }

    public double CpuPercent => _load.CpuPercent ?? 0;

    public double GpuPercent => _load.GpuPercent ?? 0;

    public string GraphicsMemory => _machine is { GraphicsMemoryBytes: > 0 } m ? T("{0:0} GB", Math.Round(m.GraphicsMemoryBytes / 1073741824.0)) : string.Empty;

    /// <summary>Called every few seconds while the home page is visible (never in the background).</summary>
    public LiveLoad ReadLoad() => _system.ReadLoad();

    public void ApplyLoad(LiveLoad load)
    {
        _load = load ?? LiveLoad.Unknown;
        OnPropertyChanged(nameof(CpuPercent));
        OnPropertyChanged(nameof(ProcessorDetail));
        OnPropertyChanged(nameof(GpuPercent));
        OnPropertyChanged(nameof(GraphicsDetail));
    }

    public string Graphics => _machine is null ? "…" : ShortGraphics(_machine.Graphics);

    public string GraphicsFull => _machine?.Graphics ?? string.Empty;

    public string GraphicsDetail
    {
        get
        {
            var parts = new List<string>();
            if (_load.GpuPercent is { } gpu)
            {
                parts.Add(T("Load {0:0} %", gpu));
            }

            if (GraphicsMemory.Length > 0)
            {
                parts.Add(T("{0} VRAM", GraphicsMemory));
            }

            if (parts.Count == 0 && _machine?.GraphicsDriver is { Length: > 0 } driver)
            {
                parts.Add(T("Driver {0}", driver));
            }

            return string.Join(" · ", parts);
        }
    }

    public string GraphicsTooltip => _machine?.GraphicsDriver is { Length: > 0 } driver ? T("{0} · driver {1}", GraphicsFull, driver) : GraphicsFull;

    public string Memory => _machine is null ? "…" : T("{0:0} GB", Math.Round(_machine.MemoryBytes / 1073741824.0));

    public double MemoryPercent => _machine is { MemoryBytes: > 0, MemoryInUseBytes: > 0 } m ? 100.0 * m.MemoryInUseBytes / m.MemoryBytes : 0;

    public string MemoryDetail => _machine is { MemoryInUseBytes: > 0 } m ? T("{0:0.0} GB in use", m.MemoryInUseBytes / 1073741824.0) : string.Empty;

    public string DisksTitle => _machine is null ? "…"
        : N(_machine.Disks.Count, "{0} drive · {1}", "{0} drives · {1}", ByteSize.Format(_machine.Disks.Sum(d => d.TotalBytes)));

    public string DisksDetail => SystemDisk is { } d ? T("{0} {1:P0} full", d.Root.TrimEnd('\\'), d.UsedRatio) : string.Empty;

    public double SystemDiskPercent => SystemDisk is { } d ? d.UsedRatio * 100 : 0;

    public string SystemDiskKind => SystemDisk is { } d ? DriveSummary.FillKindFor(d.UsedRatio) : "Good";

    private DiskSpace? SystemDisk => _machine?.Disks.FirstOrDefault(d => d.Root.StartsWith(Environment.GetEnvironmentVariable("SystemDrive") ?? "C:", StringComparison.OrdinalIgnoreCase))
        ?? (_machine is { Disks.Count: > 0 } m ? m.Disks[0] : null);

    /// <summary>"AMD Ryzen 5 5600X 6-Core Processor" → "Ryzen 5 5600X"; the full name stays in the tooltip.</summary>
    public static string ShortProcessor(string name)
    {
        var text = name;
        foreach (var noise in new[] { "(R)", "(TM)", "(tm)", "CPU", "Processor", "AMD ", "Intel " })
        {
            text = text.Replace(noise, " ", StringComparison.OrdinalIgnoreCase);
        }

        text = System.Text.RegularExpressions.Regex.Replace(text, @"\b\d+-Core\b|@.*$|\bwith Radeon.*$", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? name : text;
    }

    /// <summary>"NVIDIA GeForce RTX 4070" → "RTX 4070"; the full name stays in the tooltip.</summary>
    public static string ShortGraphics(string name)
    {
        var first = name.Split(" + ")[0];
        foreach (var brand in new[] { "NVIDIA GeForce ", "NVIDIA ", "AMD Radeon ", "AMD ", "Intel(R) ", "Intel " })
        {
            if (first.StartsWith(brand, StringComparison.OrdinalIgnoreCase) && first.Length > brand.Length)
            {
                first = first[brand.Length..];
                break;
            }
        }

        return first;
    }

    // ---- Areas: the five sectors of the health ring, clockwise from 12 o'clock ----

    public IReadOnlyList<HomeArea> Areas
    {
        get
        {
            var health = Health;
            HomeArea Area(string id, string name, string kind, string note) => new(id, name, health.AreaScore(id), kind, note);
            return
            [
                Area("disk", T("Storage"), DiskKind, DiskNote) with { Tip = DriveHealthDetail is { Length: > 0 } drives ? drives : null },
                Area("drivers", T("Drivers"), DriverKind, DriverNote),
                Area("cve", T("Vulnerabilities"), VulnerabilityKind, VulnerabilityNote),
                Area("registry", T("Registry"), RegistryKind, RegistryNote),
                Area("security", T("Security"), health.TabKinds.GetValueOrDefault("security", "Neutral"), SecurityNote),
            ];
        }
    }

    private string DiskNote => string.Join(" · ", new[]
    {
        DisksDetail,
        DrivesWorst is DriveHealthState.Watch or DriveHealthState.Critical ? DriveHealthValue : string.Empty,
    }.Where(t => t.Length > 0)) is { Length: > 0 } text ? text : T("Not checked yet");

    private string DriverNote => Snapshot.Drivers is not { } d ? T("Not checked yet")
        : d.Problems > 0 ? $"{N(d.Total, "{0} driver", "{0} drivers")} · {T("{0} with a problem", d.Problems)}"
        : N(d.Total, "{0} driver", "{0} drivers");

    private string VulnerabilityNote => Snapshot.Vulnerabilities is not { DatabaseDate: not null, Programs: > 0 } v ? VulnerabilityState
        : N(v.Programs, "{0} program to update", "{0} programs to update") + (v.Exploited > 0 ? " · " + T("{0} exploited", v.Exploited) : string.Empty);

    private string RegistryNote => Snapshot.Registry switch
    {
        null => T("Not checked yet"),
        { Safe: 0, ToCheck: 0 } => T("Clean"),
        { ToCheck: 0 } r => T("{0} safe to remove", r.Safe),
        { } r => $"{T("{0} safe to remove", r.Safe)} · {T("{0} to check", r.ToCheck)}",
    };

    private string SecurityNote => Snapshot.Security is not { Checks.Count: > 0 } s ? T("Not checked yet")
        : s.Checks.Count(c => c.State is SecurityState.Off or SecurityState.Warning) is > 0 and var todo
            ? $"{N(todo, "{0} point to improve", "{0} points to improve")} · {T("{0} in place", s.Checks.Count(c => c.State == SecurityState.Good))}"
            : T("{0} in place", s.Checks.Count(c => c.State == SecurityState.Good));

    // ---- Disk card ----

    public bool HasDisk => Snapshot.Disk is not null;

    /// <summary>A drive in trouble comes first, then a full one.</summary>
    public string DiskState => DrivesWorst == DriveHealthState.Critical ? T("Back up now")
        : Snapshot.Disk?.UsedRatio >= 0.9 ? T("Almost full")
        : DrivesWorst == DriveHealthState.Watch ? T("Worth watching")
        : Snapshot.Disk is null ? T("Not checked yet")
        : "OK";

    public string DiskKind => DrivesWorst == DriveHealthState.Critical ? "Critical"
        : Snapshot.Disk?.UsedRatio >= 0.9 || DrivesWorst == DriveHealthState.Watch ? "Warning"
        : Snapshot.Disk is null ? "Neutral"
        : "Good";

    /// <summary>T("Healthy") when every drive that answers is fine; otherwise the letter and state of the worst one.</summary>
    public string DriveHealthValue => Snapshot.Drives?.Drives.MaxBy(d => d.State) switch
    {
        null => "–",
        { State: DriveHealthState.NotReported } => T("Not reported"),
        { State: DriveHealthState.Healthy } => T("Healthy"),
        { State: DriveHealthState.Critical } d => T("{0} serious problem", d.Root.TrimEnd('\\')),
        { } d => T("{0} worth watching", d.Root.TrimEnd('\\')),
    };

    /// <summary>One line per drive, e.g. "C: Healthy · 41 °C".</summary>
    public string DriveHealthDetail => string.Join('\n', (Snapshot.Drives?.Drives ?? []).Select(d => $"{d.Root.TrimEnd('\\')} {d.Line}"));

    private DriveHealthState DrivesWorst => Snapshot.Drives?.Worst ?? DriveHealthState.NotReported;

    public IReadOnlyList<FolderRow> TopFolders
    {
        get
        {
            // System drive from the last refresh, other drives from their last scan in the Storage tab.
            var folders = FolderHistory.Merge(Snapshot.Disk, _folderHistory);
            var max = folders.Count == 0 ? 1 : Math.Max(1, folders.Max(f => f.Bytes));
            return folders.Select(f => new FolderRow(f.Path, ByteSize.Format(f.Bytes), 100.0 * f.Bytes / max)).ToList();
        }
    }

    // ---- Drivers card ----

    public string DriverState => Snapshot.Drivers is null ? T("Not checked yet") : Snapshot.Drivers.Problems > 0 ? T("Device problem") : "OK";

    public string DriverKind => Snapshot.Drivers is null ? "Neutral" : Snapshot.Drivers.Problems > 0 ? "Critical" : "Good";

    // ---- Vulnerabilities card ----

    public bool HasVulnerabilityDatabase => Snapshot.Vulnerabilities?.DatabaseDate is not null;

    public string VulnerabilityState => Snapshot.Vulnerabilities switch
    {
        null => T("Not checked yet"),
        { DatabaseDate: null } => T("Database not downloaded"),
        { Exploited: > 0 } => T("Actively exploited flaw"),
        { Programs: > 0 } => T("Updates needed"),
        _ => T("No known flaw"),
    };

    public string VulnerabilityKind => Snapshot.Vulnerabilities switch
    {
        null or { DatabaseDate: null } => "Neutral",
        { Exploited: > 0 } => "Critical",
        { Programs: > 0 } => "Warning",
        _ => "Good",
    };

    public IReadOnlyList<FlawRow> LatestFlaws => (Snapshot.Vulnerabilities?.Latest ?? []).Select(f => new FlawRow(f)).ToList();

    public bool HasLatestFlaws => LatestFlaws.Count > 0;

    public string FlawsEmptyText => Snapshot.Vulnerabilities switch
    {
        null => T("Refresh to compare your programs with the vulnerability database."),
        { DatabaseDate: null } => T("Download the vulnerability database once from the Vulnerabilities tab: only public data is downloaded."),
        _ => T("No known flaw in your programs. Well done."),
    };

    public string FlawsSource => Snapshot.Vulnerabilities?.DatabaseDate is { } date
        ? T("NVD and CISA KEV · database of {0:d}", date.ToLocalTime())
        : T("NVD and CISA KEV");

    // ---- Registry card ----

    public string RegistryState => Snapshot.Registry switch
    {
        null => T("Not checked yet"),
        { Hijackable: > 0 } or { ToCheck: > 0 } => T("To review"),
        { Safe: > 0 } => T("Leftovers to clean"),
        _ => T("Clean"),
    };

    public string RegistryKind => Snapshot.Registry switch
    {
        null => "Neutral",
        { Hijackable: > 0 } => "Critical",
        { ToCheck: > 0 } => "Warning",
        _ => "Good",
    };

    // ---- Security card (A-04) ----

    public IReadOnlyList<SecurityRow> SecurityChecks => (Snapshot.Security?.Checks ?? []).Select(c => new SecurityRow(c)).ToList();

    /// <summary>What Home shows of them: the points to improve first, then the main protections, six at most. The tab has the rest.</summary>
    public IReadOnlyList<SecurityRow> SecurityTiles => SecurityChecks
        .OrderBy(r => r.Check.State switch { SecurityState.Off => 0, SecurityState.Warning => 1, _ => 2 })
        .ThenBy(r => r.Check.Id is SecurityRules.AntivirusId or SecurityRules.FirewallId or SecurityRules.UpdatesId or SecurityRules.UacId or SecurityRules.SecureBootId ? 0 : 1)
        .Take(6)
        .ToList();

    // ---- Health score (A-03) ----

    public HealthResult Health => HealthScore.Compute(Snapshot, _clock.GetUtcNow());

    public bool HasScore => LastCheck is not null;

    public double ScoreValue => HasScore ? Health.Score : 0;

    public string ScoreText => HasScore ? Health.Score.ToString(CultureInfo.CurrentCulture) : "–";

    public string ScoreLabel => HasScore ? Health.Label : T("Not checked yet");

    public string ScoreKind => HasScore ? Health.Kind : "Neutral";

    /// <summary>The ring in words, for screen readers.</summary>
    public string ScoreSpoken => $"{T("Overall score")}, {ScoreText} / 100, {ScoreLabel}";

    public IReadOnlyList<HealthAction> TopActions => Health.Actions.Take(3).ToList();

    public string ScoreDetail
    {
        get
        {
            if (!HasScore)
            {
                return T("Refresh to get your score.");
            }

            var top = TopActions;
            var text = top.Count == 0
                ? T("Nothing to fix right now.")
                : N(top.Count, "{0} action would bring you to {1}.", "{0} actions would bring you to {1}.", Math.Min(100, Health.Score + top.Sum(a => a.Points)));
            return Health.Stale.Count > 0
                ? text + " " + T("Some results are over {0:0} days old: refresh to count them.", HealthScore.StaleAfter.TotalDays)
                : text;
        }
    }

    /// <summary>Colour family per tab id ("Good", "Warning", "Critical", "Neutral"), for the menu dots.</summary>
    public IReadOnlyDictionary<string, string> TabKinds => Health.TabKinds;

    public DateTimeOffset? LastCheck => new[] { Snapshot.Disk?.CheckedAt, Snapshot.Drivers?.CheckedAt, Snapshot.Vulnerabilities?.CheckedAt, Snapshot.Registry?.CheckedAt }
        .Where(d => d is not null)
        .Max();

    /// <summary>Opens the page: machine summary and cache at once; the first time ever, runs every check.</summary>
    public async Task EnsureLoadedAsync()
    {
        await LoadFolderHistoryAsync().ConfigureAwait(true);
        if (_isLoaded)
        {
            OnPropertyChanged(nameof(Subtitle));
            return;
        }

        _isLoaded = true;
        try
        {
            _machine = await Task.Run(_system.ReadMachine).ConfigureAwait(true);
        }
#pragma warning disable CA1031 // A machine summary error must not stop the page.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("home", "machine summary failed", e);
        }

        var cached = await Task.Run(() => HealthStore.Load(_cachePath)).ConfigureAwait(true);
        var security = await ReadSecurityAsync().ConfigureAwait(true);
        var drives = await ReadDrivesAsync().ConfigureAwait(true);
        Snapshot = cached with
        {
            Security = security ?? cached.Security,
            Drives = drives ?? cached.Drives,

            // Already reported by a tab while the page was loading.
            Drivers = Snapshot.Drivers ?? cached.Drivers,
            Registry = Snapshot.Registry ?? cached.Registry,
            Vulnerabilities = Snapshot.Vulnerabilities ?? cached.Vulnerabilities,
        };
        _isCacheRead = true;
        if (LastCheck is null)
        {
            await RefreshCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    /// <summary>Other drives' largest folders, as the Storage tab last measured them.</summary>
    private async Task LoadFolderHistoryAsync()
    {
        if (_folderHistoryPath is null)
        {
            return;
        }

        var path = _folderHistoryPath;
        _folderHistory = await Task.Run(() => FolderHistory.Load(path)).ConfigureAwait(true);
        OnPropertyChanged(nameof(TopFolders));
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsRefreshing = true;
        try
        {
            // A tab can report a result meanwhile (see the Apply methods): each step starts from the current
            // snapshot and never replaces a result found after the step began.
            Status = T("Checking Windows protections...");
            var security = await ReadSecurityAsync().ConfigureAwait(true);
            Snapshot = Snapshot with { Security = security ?? Snapshot.Security };

            Status = T("Asking the drives for their health...");
            var drives = await ReadDrivesAsync().ConfigureAwait(true);
            Snapshot = Snapshot with { Drives = drives ?? Snapshot.Drives };

            Status = T("Checking drivers...");
            var began = _clock.GetUtcNow();
            var drivers = await Try("drivers", () => _checks.Drivers(cancellationToken), Snapshot.Drivers).ConfigureAwait(true);
            Snapshot = Snapshot.Drivers?.CheckedAt > began ? Snapshot : Snapshot with { Drivers = drivers };

            Status = T("Checking the registry...");
            began = _clock.GetUtcNow();
            var registry = await Try("registry", () => _checks.Registry(cancellationToken), Snapshot.Registry).ConfigureAwait(true);
            Snapshot = Snapshot.Registry?.CheckedAt > began ? Snapshot : Snapshot with { Registry = registry };

            Status = T("Comparing your programs with the vulnerability database...");
            began = _clock.GetUtcNow();
            var flaws = await Try("cve", () => _checks.Vulnerabilities(cancellationToken), Snapshot.Vulnerabilities).ConfigureAwait(true);
            Snapshot = Snapshot.Vulnerabilities?.CheckedAt > began ? Snapshot : Snapshot with { Vulnerabilities = flaws };

            Status = T("Measuring the largest folders (about a minute)...");
            var progress = new Progress<ScanProgress>(p =>
            {
                if (IsRefreshing)
                {
                    Status = T("Measuring the largest folders: {0:0}%", p.Percent);
                }
            });
            var folders = await Try("disk", () => _checks.Disk(progress, cancellationToken), Snapshot.Disk).ConfigureAwait(true);
            Snapshot = Snapshot with { Disk = folders };
        }
        catch (OperationCanceledException)
        {
            // Keep what was refreshed so far.
        }
        finally
        {
            IsRefreshing = false;
            Status = string.Empty;
        }

        if (_folderHistoryPath is not null && Snapshot.Disk is { } disk)
        {
            try
            {
                FolderHistory.Record(_folderHistoryPath, new DriveFolders(disk.Root, disk.CheckedAt, disk.TopFolders));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Current.Error("home", "folder history not saved", e);
            }
        }

        SaveCache();
    }

    private async Task ExportReportAsync(CancellationToken cancellationToken)
    {
        if (ChooseReportAsync is null || PickReportPathAsync is null)
        {
            return;
        }

        ExportMessage = string.Empty;
        if (await ChooseReportAsync().ConfigureAwait(true) is not { } audience
            || await PickReportPathAsync(T("HubWarden health report {0:yyyy-MM-dd}", _clock.GetLocalNow())).ConfigureAwait(true) is not { } path)
        {
            return;
        }

        try
        {
            var html = HealthReport.Build(this, audience, SettingsViewModel.Version, _clock.GetUtcNow());
            await File.WriteAllTextAsync(path, html, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ExportSucceeded = false;
            ExportMessage = T("The report could not be saved: {0}", e.Message);
            AppLog.Current.Error("home", "report not saved", e);
            return;
        }

        AppLog.Current.Info("home", $"report exported audience={audience}"); // No path: it is personal data.
        ExportSucceeded = true;
        var opened = OpenReportAsync is not null && await OpenReportAsync(path).ConfigureAwait(true);
        ExportMessage = opened
            ? T("Saved to {0}. To get a PDF, print it from your browser.", path)
            : T("Saved to {0}. Open it with your browser.", path);
    }

    /// <summary>A reading made in the Drivers tab: Home shows it without running the check again.</summary>
    public void ApplyDrivers(IReadOnlyList<InstalledDriver> drivers) =>
        Apply(s => s with { Drivers = HomeSources.Summarize(_clock, drivers) });

    /// <summary>A reading made in the Security tab.</summary>
    public void ApplySecurity(IReadOnlyList<SecurityCheck> checks) =>
        Apply(s => s with { Security = new SecurityHealth(_clock.GetUtcNow(), checks) });

    /// <summary>An analysis made in the Registry tab.</summary>
    public void ApplyRegistry(IReadOnlyList<RegistryIssue> issues) =>
        Apply(s => s with { Registry = HomeSources.Summarize(_clock.GetUtcNow(), issues) });

    /// <summary>A comparison made in the Vulnerabilities tab, usually right after the database was downloaded.</summary>
    public void ApplyVulnerabilities(DateTimeOffset? databaseDate, IReadOnlyList<SoftwareMatch> matches, DismissedFlaws dismissed) =>
        Apply(s => s with { Vulnerabilities = HomeSources.Summarize(_clock.GetUtcNow(), databaseDate, matches, dismissed) });

    private void Apply(Func<HealthSnapshot, HealthSnapshot> change)
    {
        Snapshot = change(Snapshot);

        // Before the cache is read, saving would erase the results of the other tabs.
        if (_isCacheRead)
        {
            SaveCache();
        }
    }

    private void SaveCache()
    {
        try
        {
            HealthStore.Save(_cachePath, Snapshot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Current.Error("home", "cache not saved", e);
        }
    }

    private async Task<SecurityHealth?> ReadSecurityAsync()
    {
        try
        {
            var checks = await Task.Run(_system.ReadSecurity).ConfigureAwait(true);
            return new SecurityHealth(_clock.GetUtcNow(), checks);
        }
#pragma warning disable CA1031 // Shown as "not reported" instead of crashing the page.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("home", "security check failed", e);
            return null;
        }
    }

    private async Task<DrivesHealth?> ReadDrivesAsync()
    {
        if (_drives is not { } read)
        {
            return null;
        }

        try
        {
            return new DrivesHealth(_clock.GetUtcNow(), await Task.Run(read).ConfigureAwait(true));
        }
#pragma warning disable CA1031 // Shown as "–" instead of crashing the page.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("home", "drive health check failed", e);
            return null;
        }
    }

    /// <summary>One failing check keeps its previous result and does not stop the others.</summary>
    private static async Task<T?> Try<T>(string area, Func<Task<T>> check, T? previous)
        where T : class
    {
        try
        {
            return await check().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // Shown as "not checked" instead of crashing the page.
        catch (Exception e)
#pragma warning restore CA1031
        {
            AppLog.Current.Error("home", $"{area} check failed", e);
            return previous;
        }
    }

    private string Ago(DateTimeOffset when)
    {
        var span = _clock.GetUtcNow() - when;
        return span.TotalMinutes < 1 ? T("just now")
            : span.TotalHours < 1 ? T("{0} min ago", (int)span.TotalMinutes)
            : span.TotalDays < 1 ? T("today {0:HH:mm}", when.ToLocalTime())
            : span.TotalDays < 2 ? T("yesterday")
            : T("{0} days ago", (int)span.TotalDays);
    }
}

public sealed record FolderRow(string Path, string Size, double Percent)
{
    public string Name => Path.TrimEnd('\\', '/') is var trimmed && trimmed.LastIndexOfAny(['\\', '/']) is var i and >= 0 && i < trimmed.Length - 1
        ? trimmed[(i + 1)..]
        : Path;

    /// <summary>Drive letter of the folder ("C:"), shown next to its name; empty when the path has none.</summary>
    public string Drive => Path.Length >= 2 && Path[1] == ':' && char.IsAsciiLetter(Path[0])
        ? char.ToUpperInvariant(Path[0]) + ":"
        : string.Empty;

    public bool HasDrive => Drive.Length > 0;
}

/// <summary>One sector of the health ring and its row beside it. Kind gives the colour, the note says why in a few words.</summary>
public sealed record HomeArea(string Id, string Name, int? Score, string Kind, string Note)
{
    /// <summary>Longer detail shown when pointing at the row; null = none.</summary>
    public string? Tip { get; init; }

    public string ScoreText => Score?.ToString(CultureInfo.CurrentCulture) ?? "–";

    public string State => Kind switch
    {
        "Good" => T("Good shape"),
        "Warning" => T("Needs attention"),
        "Critical" => T("At risk"),
        _ => T("Not checked yet"),
    };

    /// <summary>Read as one sentence by screen readers.</summary>
    public string Spoken => $"{Name}, {ScoreText} / 100, {State}, {Note}";
}

public sealed record FlawRow(FlawItem Flaw)
{
    public string Program => Flaw.Program;

    public string CveId => Flaw.CveId;

    public string Summary => Flaw.Summary;

    public string Severity => Flaw.Exploited ? T("Exploited") : SeverityText.Of(Flaw.Severity);

    /// <summary>Pill colour (docs/design.md): exploited or critical red, high amber, the rest neutral.</summary>
    public string Kind => Flaw.Exploited || Flaw.Severity.Equals("CRITICAL", StringComparison.OrdinalIgnoreCase) ? "Critical"
        : Flaw.Severity.Equals("HIGH", StringComparison.OrdinalIgnoreCase) ? "Warning"
        : "Neutral";
}

public sealed record SecurityRow(SecurityCheck Check)
{
    public string Name => Check.Name;

    public string Detail => Check.Detail;

    /// <summary>Pill colour: off is red, half-on amber, unknown neutral (never alarming when Windows does not say).</summary>
    public string Kind => SecurityRowViewModel.KindOf(Check.State);

    /// <summary>Same words as the Security tab.</summary>
    public string StateText => SecurityRowViewModel.TextOf(Check.State);
}
