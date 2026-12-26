using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Modules.Drivers;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Drivers;

/// <summary>One device line: name and status on top, category, publisher, version and date below.</summary>
public sealed class DriverRowViewModel(InstalledDriver driver, DateOnly today) : ObservableObject
{
    private DriverStatus _status = DriverRules.Evaluate(driver, null, today);
    private DriverOffer? _offer;
    private bool _isChecked;

    public InstalledDriver Driver { get; } = driver;

    public string Name => Driver.DeviceName;

    public string Meta => string.Join(" · ", new[] { Driver.Category, Driver.Publisher, Driver.Version, Driver.Date is null ? string.Empty : DriverDate.Format(Driver.Date) }
        .Where(s => s.Length > 0));

    public string InstalledText => Driver.Version.Length == 0
        ? T("No driver")
        : $"{Driver.Version} · {DriverDate.Format(Driver.Date)}";

    public string PublisherText => Driver.Publisher.Length > 0 ? Driver.Publisher : T("Unknown");

    public string InfText => Driver.InfName.Length > 0 ? Driver.InfName : T("None");

    public string HardwareIdText => Driver.HardwareIds.Count > 0 ? Driver.HardwareIds[0] : T("None");

    public string ProblemText => DriverText.Problem(Driver.ProblemCode);

    public string SourceText => Offer is not null
        ? T("Windows Update (signed by Microsoft)")
        : Driver.IsInbox ? T("Included with Windows") : T("Installed driver package");

    /// <summary>Newer driver offered by Windows Update, if any.</summary>
    public DriverOffer? Offer
    {
        get => _offer;
        set
        {
            if (SetProperty(ref _offer, value))
            {
                OnPropertyChanged(nameof(HasOffer));
                OnPropertyChanged(nameof(OfferedText));
                OnPropertyChanged(nameof(SourceText));
                IsChecked = value is not null;
                Status = DriverRules.Evaluate(Driver, value, today);
            }
        }
    }

    public bool HasOffer => Offer is not null;

    /// <summary>Ticked for "Install N updates". Only lines with an offer can be ticked; ticked by default.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value && Offer is not null);
    }

    public string OfferedText => Offer is null
        ? string.Empty
        : string.Join(" · ", new[] { Offer.Version, DriverDate.Format(Offer.Date) }.Where(s => s.Length > 0));

    public DriverStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusKind));
                OnPropertyChanged(nameof(HasManufacturerLink));
                OnPropertyChanged(nameof(OldText));
            }
        }
    }

    public string StatusText => DriverText.Status(Status);

    /// <summary>Official support page of the maker (generic URL from a fixed list), or null.</summary>
    public ManufacturerLink? ManufacturerLink { get; } = ManufacturerSupport.Find(driver);

    /// <summary>Shown when Windows Update has nothing for an old or failing device.</summary>
    public bool HasManufacturerLink => ManufacturerLink is not null && Status is DriverStatus.Old or DriverStatus.Problem;

    public string ManufacturerLinkText => ManufacturerLink is null ? string.Empty : T("See {0} drivers site", ManufacturerLink.Name);

    public Uri? ManufacturerUrl => ManufacturerLink?.Url;

    public string OldText => Status == DriverStatus.Old
        ? T("This driver is more than {0} years old and Windows Update offers nothing newer. The maker's site may have a newer version.", DriverRules.OldAfterYears)
        : string.Empty;

    /// <summary>Colour family of the status pill: Good, Warning, Critical or Neutral (see docs/design.md).</summary>
    public string StatusKind => Status switch
    {
        DriverStatus.UpdateAvailable => "Warning",
        DriverStatus.Problem => "Critical",
        DriverStatus.Old => "Neutral",
        _ => "Good",
    };

    public bool Matches(string search) =>
        search.Length == 0
        || Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Driver.Category.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Driver.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Driver.Version.Contains(search, StringComparison.OrdinalIgnoreCase);
}
