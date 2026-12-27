namespace HubWarden.Core.Health;

/// <summary>Hardware and Windows summary, read locally (registry and Windows APIs). Never sent anywhere.</summary>
public sealed record MachineInfo(
    string ComputerName,
    string OperatingSystem,
    string Processor,
    string Graphics,
    long MemoryBytes,
    IReadOnlyList<DiskSpace> Disks,
    int Threads = 0,
    long MemoryInUseBytes = 0,
    string? GraphicsDriver = null,
    int CpuMhz = 0,
    long GraphicsMemoryBytes = 0);

public sealed record DiskSpace(string Root, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => TotalBytes - FreeBytes;

    public double UsedRatio => TotalBytes <= 0 ? 0 : (double)UsedBytes / TotalBytes;
}

public enum SecurityState
{
    Good,
    Warning,
    Off,
    Unknown,

    /// <summary>Not on, but a choice rather than a fault: advice only, never lowers the score.</summary>
    Optional,
}

/// <summary>One Windows protection (antivirus, firewall, Secure Boot...) and its state. Ids: <see cref="SecurityRules"/>.</summary>
public sealed record SecurityCheck(string Id, string Name, SecurityState State, string Detail)
{
    /// <summary>Secure Boot is on but still uses the certificates that expired in 2026.</summary>
    public bool OldCertificates { get; init; }

    /// <summary>What this PC has or lacks, when it changes the advice or the Windows screen to open.</summary>
    public SecurityHint Hint { get; init; }
}

public sealed record SecurityHealth(DateTimeOffset CheckedAt, IReadOnlyList<SecurityCheck> Checks);

/// <summary>Reads the machine summary and Windows protections. Implemented in HubWarden.Platform.</summary>
public interface ISystemInfo
{
    MachineInfo ReadMachine();

    /// <summary>Asks Windows (Security Center and registry) whether its protections are on. Local only.</summary>
    IReadOnlyList<SecurityCheck> ReadSecurity();

    /// <summary>What must be known before anyone turns Secure Boot on. Local, no admin rights.</summary>
    SecureBootSetup ReadSecureBootSetup() => SecureBootSetup.Unknown;

    /// <summary>Current processor and graphics load (Windows performance counters, no admin). Null parts are unknown.</summary>
    LiveLoad ReadLoad() => LiveLoad.Unknown;
}

/// <summary>Load at one moment: processor and graphics (3D engine) in percent.</summary>
public sealed record LiveLoad(double? CpuPercent, double? GpuPercent)
{
    public static readonly LiveLoad Unknown = new(null, null);
}

public sealed record FolderSize(string Path, long Bytes);

public sealed record DiskHealth(DateTimeOffset CheckedAt, string Root, long UsedBytes, long TotalBytes, IReadOnlyList<FolderSize> TopFolders)
{
    public double UsedRatio => TotalBytes <= 0 ? 0 : (double)UsedBytes / TotalBytes;
}

/// <summary><paramref name="ProblemDevices"/>: names of the devices in error; null in results saved before 1.5.</summary>
public sealed record DriverHealth(DateTimeOffset CheckedAt, int Total, int Problems, int Old, IReadOnlyList<string>? ProblemDevices = null);

public sealed record FlawItem(string Program, string CveId, string Severity, string Summary, bool Exploited);

/// <summary>An installed program with sure flaws: how many, the most urgent one and the version that fixes them, if known.</summary>
public sealed record VulnerableProgram(string Name, string Version, int Flaws, FlawItem Worst, string? FixedVersion);

/// <summary>Sure flaws only ("To check" matches are counted apart and never lower the score). Affected is null in results saved before 1.5.</summary>
public sealed record VulnerabilityHealth(
    DateTimeOffset CheckedAt,
    DateTimeOffset? DatabaseDate,
    int Programs,
    int Exploited,
    int ToCheck,
    IReadOnlyList<FlawItem> Latest,
    IReadOnlyList<VulnerableProgram>? Affected = null);

public sealed record RegistryHealth(DateTimeOffset CheckedAt, int Safe, int ToCheck, int Hijackable);

/// <summary>Health of one drive at the last reading, with the line shown on its card.</summary>
public sealed record DriveHealthItem(string Root, DriveHealthState State, string Line);

public sealed record DrivesHealth(DateTimeOffset CheckedAt, IReadOnlyList<DriveHealthItem> Drives)
{
    public DriveHealthState Worst => Drives.Count == 0 ? DriveHealthState.NotReported : Drives.Max(d => d.State);
}

/// <summary>Last results shown on the home page, kept in %LOCALAPPDATA%\HubWarden\health.json.</summary>
public sealed record HealthSnapshot(
    DiskHealth? Disk = null,
    DriverHealth? Drivers = null,
    VulnerabilityHealth? Vulnerabilities = null,
    RegistryHealth? Registry = null,
    SecurityHealth? Security = null,
    DrivesHealth? Drives = null);
