using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Modules.Registry;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Registry;

/// <summary>One line of the Registry tab.</summary>
public sealed class RegistryRowViewModel(RegistryIssue issue) : ObservableObject
{
    // Only sure orphans are ticked by default; services, drivers and startup hooks never are.
    private bool _isChecked = issue.Risk == RegistryRisk.SafeToRemove;

    public RegistryIssue Issue { get; } = issue;

    /// <summary>Included in "Remove selected".</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? CheckedChanged;

    public string Name => Issue.Name;

    public string CategoryText => CategoryName(Issue.Category);

    public string Meta => $"{CategoryText} · {Issue.Location.DisplayPath}";

    public string StatusText => IsHijackable ? T("Exposed") : Issue.Risk == RegistryRisk.SafeToRemove ? T("Safe to remove") : T("To check");

    /// <summary>Colour family of the status pill (see docs/design.md). "To check" is amber; red is kept for a folder malware could use.</summary>
    public string StatusKind => IsHijackable ? "Critical" : Issue.Risk == RegistryRisk.SafeToRemove ? "Good" : "Warning";

    public string LocationText => string.Join(Environment.NewLine, Issue.Targets.Select(t => t.DisplayPath));

    public string CommandText => Issue.Command;

    public string MissingText => Issue.MissingPath ?? T("Not applicable: the file exists or the entry is a setting.");

    public bool HasMissingFile => Issue.MissingPath is not null;

    public bool IsHijackable => Issue.InUserWritableFolder;

    /// <summary>What removing does, in plain words.</summary>
    public string FixText => Issue.Location.Action switch
    {
        RegistryAction.ResetValue => T("Fix: put back the Windows default value ({0}).", Issue.Location.ResetTo is { Length: > 0 } v ? v : T("empty")),
        RegistryAction.DeleteValue => T("Fix: delete this value."),
        _ => Issue.Targets.Count > 1 ? T("Fix: delete these registry keys.") : T("Fix: delete this registry key."),
    };

    public bool Matches(string search) =>
        search.Length == 0
        || Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || CategoryText.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Issue.Command.Contains(search, StringComparison.OrdinalIgnoreCase);

    public static string CategoryName(RegistryCategory category) => category switch
    {
        RegistryCategory.Startup => T("Startup"),
        RegistryCategory.Services => T("Service"),
        RegistryCategory.Drivers => T("Driver"),
        RegistryCategory.Com => T("Software component"),
        RegistryCategory.ShellExtensions => T("File Explorer add-on"),
        _ => T("Startup hook"),
    };
}
