using System.Text.Json;
using System.Text.Json.Serialization;

namespace HubWarden.Core.Settings;

/// <summary>How the app looks: follow Windows, or force light or dark.</summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>Language of the interface: the Windows one when available, or a forced one.</summary>
public enum AppLanguage
{
    System,
    English,
    French,
}

/// <summary>User preferences. Kept only on this PC, in a small JSON file.</summary>
public sealed record AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter<AppTheme>))]
    public AppTheme Theme { get; init; } = AppTheme.System;

    /// <summary>Read once at start-up: a change shows the next time the app opens.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<AppLanguage>))]
    public AppLanguage Language { get; init; } = AppLanguage.System;

    /// <summary>When on, HubWarden downloads nothing at all (security data, new version).</summary>
    public bool OfflineMode { get; init; }

    /// <summary>Clean-up types the user ticked (comma separated ids). Null: never chosen, use the defaults.</summary>
    public string? CleanupTypes { get; init; }

    /// <summary>Tidy up: "Invoices\2026" rather than "Invoices\EDF\2026".</summary>
    public bool TidyByYearOnly { get; init; }

    /// <summary>Tidy up: folder chosen by the user for a kind of file. Null: the usual ones.</summary>
    public IReadOnlyDictionary<string, string>? TidyDestinations { get; init; }

    /// <summary>Tidy up: folders to look at. Null: Downloads and the Desktop.</summary>
    public IReadOnlyList<string>? TidySources { get; init; }

    /// <summary>Tidy up: suppliers added by the user, one per line ("Dupont" or "EDF = Electricity").</summary>
    public string? TidySuppliers { get; init; }

    /// <summary>Tidy up: rules written by the user, the first that matches wins.</summary>
    public IReadOnlyList<TidyUserRule>? TidyUserRules { get; init; }
}

/// <summary>"Files with one of these words go to this folder."</summary>
/// <param name="Words">As typed by the user, separated by commas.</param>
/// <param name="Folder">Full path.</param>
public sealed record TidyUserRule(string Words, string Folder);

/// <summary>
/// Loads and saves <see cref="AppSettings"/>. A missing or damaged file means defaults, never an error.
/// Saving writes a temporary file then swaps it, so a crash cannot leave half a file.
/// </summary>
public sealed class AppSettingsStore
{
    private readonly string _path;

    public AppSettingsStore(string path)
    {
        _path = path;
        Current = Load(path);
    }

    public static string DefaultPath => Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HubWarden", "settings.json");

    public AppSettings Current { get; private set; }

    /// <summary>Raised after a successful change, with the new settings.</summary>
    public event EventHandler<AppSettings>? Changed;

    /// <summary>Applies a change and saves it. Returns false if the file could not be written (the change still applies for this session).</summary>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var next = change(Current);
        if (next == Current)
        {
            return true;
        }

        Current = next;
        var saved = TrySave(next);
        Changed?.Invoke(this, next);
        return saved;
    }

    /// <summary>Back to defaults; the settings file is deleted.</summary>
    public bool Reset()
    {
        var saved = true;
        try
        {
            File.Delete(_path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            saved = false;
        }

        if (Current != new AppSettings())
        {
            Current = new AppSettings();
            Changed?.Invoke(this, Current);
        }

        return saved;
    }

    private static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings();
            }

            using var stream = File.OpenRead(path);
            var settings = JsonSerializer.Deserialize(stream, AppSettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            return settings with
            {
                Theme = Enum.IsDefined(settings.Theme) ? settings.Theme : AppTheme.System,
                Language = Enum.IsDefined(settings.Language) ? settings.Language : AppLanguage.System,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    private bool TrySave(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(settings, AppSettingsJsonContext.Default.AppSettings));
            File.Move(temp, _path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;
