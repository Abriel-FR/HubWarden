using HubWarden.Presentation.Disk;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>"Tidy up" part of the Storage tab.</summary>
public sealed partial class TidyView : UserControl
{
    private TidyViewModel _viewModel = null!;

    public TidyView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PickFolderAsync = DiskPage.PickFolderAsync;
            ViewModel.ConfirmAsync = ConfirmAsync;
            ViewModel.ConfirmReadAsync = ConfirmReadAsync;
        };
        Unloaded += (_, _) =>
        {
            ViewModel.PickFolderAsync = null;
            ViewModel.ConfirmAsync = null;
            ViewModel.ConfirmReadAsync = null;
        };
    }

    /// <summary>Set by the page before the view is shown.</summary>
    public TidyViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    public static InfoBarSeverity SeverityOf(bool isWarning) => isWarning ? InfoBarSeverity.Warning : InfoBarSeverity.Success;

    public void OnShown() => _ = ViewModel.ShowAsync(); // handles its own errors

    // The list clears its selection while it is refilled: only a real choice changes the panel.
    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is TidyRowViewModel row)
        {
            ViewModel.SelectedRow = row;
        }
    }

    private void OnFileSelected(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectedFile = ((ListView)sender).SelectedItem as TidyFileViewModel;

    // The box has three looks but only two answers: all the files of the row, or none.
    private void OnRowBoxClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TidyRowViewModel row)
        {
            row.Toggle();
        }
    }

    private void OnTickAllClick(object sender, RoutedEventArgs e) => ViewModel.SelectedRow?.TickAll();

    private async void OnHistoryOpening(object? sender, object e) => await ViewModel.LoadHistoryAsync();

    private void OnUndoRunClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TidyRunViewModel run)
        {
            HistoryFlyout.Hide();
            ViewModel.UndoRunCommand.Execute(run);
        }
    }

    private async void OnSuppliersClick(object sender, RoutedEventArgs e)
    {
        var box = new TextBox { AcceptsReturn = true, Height = 180, Text = ViewModel.Suppliers, PlaceholderText = T("Dupont\nEDF = Electricity") };
        AutomationProperties.SetName(box, T("Your suppliers"));
        var text = new TextBlock
        {
            Text = T("One per line: the word to look for in the file name. HubWarden already knows the most common ones. To choose the folder name, write: word = folder."),
            TextWrapping = TextWrapping.Wrap,
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Your suppliers"),
            Content = new StackPanel { Spacing = 12, Children = { text, box } },
            PrimaryButtonText = T("Save"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.None,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.Suppliers = box.Text;
        }
    }

    private async void OnRulesClick(object sender, RoutedEventArgs e) => await new TidyRulesDialog(ViewModel) { XamlRoot = XamlRoot }.ShowAsync();

    private async Task<TidyReadAnswer> ConfirmReadAsync(TidyReadQuestion question)
    {
        var content = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = question.Text, TextWrapping = TextWrapping.Wrap } } };
        CheckBox? ocr = null;
        if (question.Ocr is not null)
        {
            ocr = new CheckBox { Content = question.Ocr };
            content.Children.Add(ocr);
            content.Children.Add(new TextBlock
            {
                Text = question.OcrDetail,
                Margin = new Thickness(28, -12, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = question.Title,
            Content = content,
            PrimaryButtonText = T("Read"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() != ContentDialogResult.Primary ? TidyReadAnswer.Cancel
            : ocr is null or { IsChecked: true } ? TidyReadAnswer.TextAndOcr
            : TidyReadAnswer.Text;
    }

    private async Task<bool> ConfirmAsync(TidyQuestion question)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = question.Title,
            Content = question.Text,
            PrimaryButtonText = question.Yes,
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
