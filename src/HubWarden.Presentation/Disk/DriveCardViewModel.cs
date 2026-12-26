using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Core.Health;
using HubWarden.Modules.Disk;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Disk;

/// <summary>One drive card of the Storage tab: used space at once, health as soon as the drive has answered.</summary>
public sealed class DriveCardViewModel(DriveSummary drive) : ObservableObject
{
    private DriveHealth? _health;

    public DriveSummary Drive { get; } = drive;

    /// <summary>Null until the drive has been asked.</summary>
    public DriveHealth? Health
    {
        get => _health;
        set
        {
            _health = value;
            OnPropertyChanged(string.Empty); // every text below comes from it
        }
    }

    public bool HasHealth => Health is not null;

    /// <summary>Good, Warning, Critical or Neutral (docs/design.md status colours); empty before the answer.</summary>
    public string HealthKind => Health is { } h ? DriveHealthText.Kind(h.State) : string.Empty;

    public string HealthLine => Health is { } h ? DriveHealthText.Line(h) : string.Empty;

    /// <summary>Read by screen readers on the health button.</summary>
    public string HealthName => T("Health of {0}: {1}. Show details", Drive.Name, HealthLine);

    public string HealthTitle => T("Drive health · {0}", Drive.RootPath.TrimEnd('\\'));

    public string HealthLabel => Health is { } h ? DriveHealthText.Label(h.State) : string.Empty;

    public string HealthDrive => Health is { } h ? DriveHealthText.DriveName(h) : string.Empty;

    public bool HasHealthDrive => HealthDrive.Length > 0;

    public string HealthAdvice => Health is { } h ? DriveHealthText.Advice(h) : string.Empty;

    public string HealthNote => Health is { } h ? DriveHealthText.Note(h) : string.Empty;

    public IReadOnlyList<DriveFact> HealthFacts => Health is { } h ? DriveHealthText.Facts(h) : [];

    public bool HasHealthFacts => HealthFacts.Count > 0;
}
