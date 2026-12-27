using HubWarden.Presentation.Disk;
using Microsoft.UI.Xaml.Controls;

namespace HubWarden.App.Views;

/// <summary>The rules of the user for "Tidy up". Stays open while one of them is incomplete.</summary>
public sealed partial class TidyRulesDialog : ContentDialog
{
    public TidyRulesDialog(TidyViewModel tidy)
    {
        ArgumentNullException.ThrowIfNull(tidy);
        ViewModel = tidy.EditRules();
        InitializeComponent();
        PrimaryButtonClick += (_, e) => e.Cancel = !tidy.TrySaveRules(ViewModel);
    }

    public TidyRulesViewModel ViewModel { get; }
}
