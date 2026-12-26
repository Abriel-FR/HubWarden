using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Registry;

/// <summary>Registry roots HubWarden reads. Nothing else is ever opened.</summary>
public enum RegistryRoot
{
    CurrentUser,
    LocalMachine,
}

/// <summary>Groups shown in the Registry tab.</summary>
public enum RegistryCategory
{
    Startup,
    Services,
    Drivers,
    Com,
    ShellExtensions,
    Persistence,
}

/// <summary>
/// How sure HubWarden is. <see cref="SafeToRemove"/>: the entry points to a file that no longer exists.
/// <see cref="ToCheck"/>: removing it could matter (services, drivers) or the entry may be legitimate (persistence).
/// </summary>
public enum RegistryRisk
{
    SafeToRemove,
    ToCheck,
}

/// <summary>What a fix does to one registry location.</summary>
public enum RegistryAction
{
    DeleteKey,
    DeleteValue,
    ResetValue,
}

/// <summary>One registry change a fix would make. <paramref name="ValueName"/> is null for a whole key.</summary>
public sealed record RegistryTarget(
    RegistryRoot Root,
    string KeyPath,
    string? ValueName,
    RegistryAction Action,
    string? ResetTo = null)
{
    public string DisplayPath =>
        (Root == RegistryRoot.CurrentUser ? @"HKEY_CURRENT_USER\" : @"HKEY_LOCAL_MACHINE\") + KeyPath
        + (ValueName is null ? string.Empty : $" → {(ValueName.Length == 0 ? T("(Default)") : ValueName)}");
}

/// <summary>One thing the registry analysis found.</summary>
public sealed record RegistryIssue(
    RegistryCategory Category,
    RegistryRisk Risk,
    string Name,
    string Explanation,
    string Command,
    string? MissingPath,
    bool InUserWritableFolder,
    IReadOnlyList<RegistryTarget> Targets)
{
    /// <summary>Stable key of the issue (same entry = same id between two analyses).</summary>
    public string Id => string.Join('|', Targets.Select(t => $"{t.Root}:{t.KeyPath}:{t.ValueName}"));

    public RegistryTarget Location => Targets[0];

    /// <summary>
    /// Short fingerprint of <see cref="Id"/> (12 hex chars). This is all the app sends to the elevated helper:
    /// the helper analyses the registry itself and only fixes issues it found with the same fingerprint.
    /// </summary>
    public string FixId => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Id)))[..12];
}

/// <summary>Result of a file check. <see cref="Unknown"/> (no access, disk not present) never counts as missing.</summary>
public enum FileState
{
    Exists,
    Missing,
    Unknown,
}

/// <summary>Read-only access to the registry, so the rules can be tested without Windows.</summary>
/// <summary>Registry value types HubWarden can back up (same numbers as Windows).</summary>
public enum RegKind
{
    None = 0,
    Text = 1,
    ExpandText = 2,
    Bytes = 3,
    DWord = 4,
    MultiText = 7,
    QWord = 11,
    Unknown = -1,
}

public interface IRegistryView
{
    /// <summary>Value with its type, for backups. Null when absent.</summary>
    (RegKind Kind, object Data)? Raw(RegistryRoot root, string path, string name);

    IReadOnlyList<string> SubKeyNames(RegistryRoot root, string path);

    IReadOnlyList<string> ValueNames(RegistryRoot root, string path);

    /// <summary>Raw value (environment variables NOT expanded). Empty name = default value. Null when absent.</summary>
    object? Value(RegistryRoot root, string path, string name);

    /// <summary>
    /// Whether an administrator may make this change without taking ownership: false for keys that Windows protects
    /// (e.g. owned by TrustedInstaller). Such entries are never shown, since HubWarden would not be able to remove them.
    /// </summary>
    bool CanAdminChange(RegistryTarget target) => true;
}

public interface IFileProbe
{
    FileState Probe(string path);
}
