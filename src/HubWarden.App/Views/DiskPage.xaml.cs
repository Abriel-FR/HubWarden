using HubWarden.Modules.Disk;
using HubWarden.Presentation.Disk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>"Storage" tab. Logic lives in DiskViewModel; this file only handles WinUI-specific bits.</summary>
public sealed partial class DiskPage : Page
{
    public DiskPage()
    {
        InitializeComponent();
        BuildLegend();
        ApplySplit(DiskSplit.Load(DiskSplit.DefaultPath));
        Splitter.ClampOffset = ClampSplitPreview;
    }

    // The drag preview stops where the columns would stop (same limits as DiskSplit).
    private double ClampSplitPreview(double offset)
    {
        var width = SplitGrid.ActualWidth - Splitter.ActualWidth;
        if (width <= 0)
        {
            return 0;
        }

        var shown = DiskSplit.Fit(_treeShare, width);
        return (DiskSplit.Fit(DiskSplit.Move(shown, offset, width), width) - shown) * width;
    }

    // Share of the width given to the tree (D-12), remembered between sessions.
    private double _treeShare = DiskSplit.Default;

    private void ApplySplit(double share)
    {
        _treeShare = DiskSplit.Clamp(share);
        FitSplit();
    }

    // The saved share is kept as is; only what is drawn respects the minimum widths.
    private void FitSplit()
    {
        var shown = DiskSplit.Fit(_treeShare, SplitGrid.ActualWidth - Splitter.ActualWidth);
        TreeColumn.Width = new GridLength(shown, GridUnitType.Star);
        MapColumn.Width = new GridLength(1 - shown, GridUnitType.Star);
    }

    private void OnSplitGridSizeChanged(object sender, SizeChangedEventArgs e) => FitSplit();

    private void OnSplitterMoved(object? sender, double delta)
    {
        var width = SplitGrid.ActualWidth - Splitter.ActualWidth;
        ApplySplit(DiskSplit.Move(DiskSplit.Fit(_treeShare, width), delta, width));
    }

    private void OnSplitterCommitted(object? sender, EventArgs e) => DiskSplit.Save(DiskSplit.DefaultPath, _treeShare);

    // Equal cards that share the row.
    private void OnDriveBoxSizeChanged(object sender, SizeChangedEventArgs e) => FitDriveCards();

    private void FitDriveCards()
    {
        if (DriveBox.ItemsPanelRoot is ItemsWrapGrid panel && ViewModel is not null)
        {
            // The box is one gap wider than the page (see its margin); an item is a card plus its gap.
            var card = DriveCardLayout.CardWidth(DriveBox.ActualWidth - DriveCardLayout.Gap, ViewModel.Drives.Count);
            panel.ItemWidth = card + DriveCardLayout.Gap;
        }
    }

    // 20 = left and right padding of a line (ItemContainerStyle).
    private void OnRowListSizeChanged(object sender, SizeChangedEventArgs e) => ViewModel?.Columns.Fit(e.NewSize.Width - 20);

    // Drive cards stay visible on all tabs; the scan buttons only make sense for Space.
    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        // Raised once while the page is still loading.
        if (DuplicatesView is null || CleanupPane is null || TidyPane is null)
        {
            return;
        }

        var duplicates = ReferenceEquals(sender.SelectedItem, DuplicatesTab);
        var cleanup = ReferenceEquals(sender.SelectedItem, CleanupTab);
        var tidy = ReferenceEquals(sender.SelectedItem, TidyTab);
        var space = !duplicates && !cleanup && !tidy;
        SpaceView.Visibility = space ? Visibility.Visible : Visibility.Collapsed;
        SpaceActions.Visibility = SpaceView.Visibility;
        DuplicatesView.Visibility = duplicates ? Visibility.Visible : Visibility.Collapsed;
        CleanupPane.Visibility = cleanup ? Visibility.Visible : Visibility.Collapsed;
        if (cleanup)
        {
            CleanupPane.OnShown();
        }

        TidyPane.Visibility = tidy ? Visibility.Visible : Visibility.Collapsed;
        if (tidy)
        {
            TidyPane.OnShown();
        }
    }

    public DiskViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ViewModel = (DiskViewModel)e.Parameter;
        CleanupPane.ViewModel = ViewModel.Cleanup!;
        TidyPane.ViewModel = ViewModel.Tidy!;
        base.OnNavigatedTo(e);
        DriveBox.SelectedItem = ViewModel.SelectedCard;
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.TreeChanged += OnTreeChanged;
        ViewModel.ConfirmRecycleAsync = ConfirmRecycleAsync;
        ViewModel.Duplicates.ConfirmAsync = ConfirmDuplicatesAsync;
        ViewModel.PickCsvPathAsync = PickCsvPathAsync;
        BuildLegend();
        DrawTreemap();
        _ = ViewModel.RefreshHealthAsync(); // handles its own errors
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.TreeChanged -= OnTreeChanged;
        ViewModel.ConfirmRecycleAsync = null;
        ViewModel.Duplicates.ConfirmAsync = null;
        ViewModel.PickCsvPathAsync = null;
        base.OnNavigatedFrom(e);
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiskViewModel.Root))
        {
            DrawTreemap();
        }

        if (e.PropertyName == nameof(DiskViewModel.SelectedRow))
        {
            UpdateHighlight();
        }

        if (e.PropertyName == nameof(DiskViewModel.TypeBreakdown))
        {
            BuildLegend();
        }

        // "Analyze this folder" and "Up" change the target: keep the drive cards in step.
        if (e.PropertyName == nameof(DiskViewModel.ScanTarget))
        {
            var card = ViewModel.SelectedCard;
            if (!ReferenceEquals(DriveBox.SelectedItem, card))
            {
                DriveBox.SelectedItem = card;
            }
        }

        if (e.PropertyName == nameof(DiskViewModel.SelectedRow) && !ReferenceEquals(RowList.SelectedItem, ViewModel.SelectedRow))
        {
            RowList.SelectedItem = ViewModel.SelectedRow;
            if (ViewModel.SelectedRow is { } row)
            {
                RowList.ScrollIntoView(row);
            }
        }
    }

    private void OnTreeChanged(object? sender, EventArgs e) => DrawTreemap();

    // Right click or keyboard menu key on a line: Explorer, copy path, Recycle Bin.
    private void OnRowContextRequested(UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not DiskRowViewModel row)
        {
            return;
        }

        args.Handled = true;
        ViewModel.SelectedRow = row;
        var protection = ViewModel.ProtectionReason(row);
        var menu = new MenuFlyout();

        var reveal = new MenuFlyoutItem { Text = T("Open in File Explorer"), Icon = new FontIcon { Glyph = "\uE838" }, IsEnabled = !row.Node.IsVirtual };
        reveal.Click += (_, _) => ViewModel.RevealCommand.Execute(row);
        menu.Items.Add(reveal);

        if (row.CanAnalyze)
        {
            var analyze = new MenuFlyoutItem { Text = T("Analyze this folder"), Icon = new FontIcon { Glyph = "\uE721" }, IsEnabled = ViewModel.IsIdle };
            analyze.Click += (_, _) => OnAnalyzeFolder(analyze, new RoutedEventArgs());
            analyze.Tag = row;
            menu.Items.Add(analyze);
        }

        var copy = new MenuFlyoutItem { Text = T("Copy path"), Icon = new FontIcon { Glyph = "\uE8C8" }, IsEnabled = !row.Node.IsVirtual };
        copy.Click += (_, _) =>
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(row.FullPath);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        };
        menu.Items.Add(copy);

        menu.Items.Add(new MenuFlyoutSeparator());
        var recycle = new MenuFlyoutItem
        {
            Text = protection is null ? T("Move to Recycle Bin") : T("Protected: {0}", protection),
            Icon = new FontIcon { Glyph = protection is null ? "\uE74D" : "\uE72E" },
            IsEnabled = protection is null,
        };
        recycle.Click += async (_, _) => await ViewModel.RecycleCommand.ExecuteAsync(row);
        menu.Items.Add(recycle);

        if (args.TryGetPosition(sender, out var point))
        {
            menu.ShowAt(sender, point);
        }
        else
        {
            menu.ShowAt((FrameworkElement)sender);
        }
    }

    private async Task<bool> ConfirmRecycleAsync(DiskRowViewModel row)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Move to Recycle Bin?"),
            Content = $"{row.FullPath}\n{(row.IsDirectory ? T("{0}, {1} files", row.SizeText, row.FilesText) : row.SizeText)}\n\n{T("You can restore it from the Recycle Bin.")}",
            PrimaryButtonText = T("Move to Recycle Bin"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void OnRowSelected(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectedRow = RowList.SelectedItem as DiskRowViewModel;

    private void OnToggle(object sender, RoutedEventArgs e) =>
        ViewModel.ToggleCommand.Execute((sender as FrameworkElement)?.Tag as DiskRowViewModel);

    private void OnRowDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) =>
        ViewModel.ToggleCommand.Execute((e.OriginalSource as FrameworkElement)?.DataContext as DiskRowViewModel);

    private void OnDriveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DriveBox.SelectedItem is DriveCardViewModel card)
        {
            ViewModel.SelectedDrive = card.Drive;
        }
    }

    private async void OnAnalyzeFolder(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DiskRowViewModel row)
        {
            await ViewModel.AnalyzeFolderCommand.ExecuteAsync(row);
        }
    }

    private void OnRefreshDrives(object sender, RoutedEventArgs e)
    {
        ViewModel.RefreshDrivesCommand.Execute(null);
        FitDriveCards();
        DriveBox.SelectedItem = ViewModel.SelectedCard;
    }

    private async void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync() is { } path)
        {
            DriveBox.SelectedItem = null;
            ViewModel.Folder = path;
        }
    }

    private void OnRevealDuplicate(object sender, RoutedEventArgs e) =>
        ViewModel.Duplicates.RevealCommand.Execute((sender as FrameworkElement)?.Tag as DuplicateFileViewModel);

    private async void OnChooseDuplicatesFolder(object sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync() is { } path)
        {
            ViewModel.Duplicates.Folder = path;
        }
    }

    public static Visibility HiddenIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    internal static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");

        // Unpackaged app: the picker must be told which window owns it.
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.Services.GetRequiredService<MainWindow>());
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    private async Task<string?> PickCsvPathAsync(string suggestedName)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add("CSV (Excel)", [".csv"]);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.Services.GetRequiredService<MainWindow>());
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    private async Task<bool> ConfirmDuplicatesAsync(int count, long bytes)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = T("Move ticked copies to Recycle Bin?"),
            Content = T("{0} file(s), {1}.\nOne copy of each file is kept. You can restore them from the Recycle Bin.", count, ByteSize.Format(bytes)),
            PrimaryButtonText = T("Move to Recycle Bin"),
            CloseButtonText = T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private IReadOnlyList<TreemapTile> _tiles = [];

    // Keep in sync with the HwTreemap*Color tokens in Themes/HubWardenTheme.xaml (docs/design.md).
    private static readonly Dictionary<FileFamily, Windows.UI.Color> FamilyColors = new()
    {
        [FileFamily.Video] = Windows.UI.Color.FromArgb(255, 0xE8, 0x60, 0x4F),
        [FileFamily.Image] = Windows.UI.Color.FromArgb(255, 0x2F, 0x9E, 0x5B),
        [FileFamily.Audio] = Windows.UI.Color.FromArgb(255, 0xA9, 0x7B, 0xEA),
        [FileFamily.Archive] = Windows.UI.Color.FromArgb(255, 0xE8, 0xA9, 0x3A),
        [FileFamily.Document] = Windows.UI.Color.FromArgb(255, 0x4F, 0x86, 0xF0),
        [FileFamily.Program] = Windows.UI.Color.FromArgb(255, 0x35, 0xCF, 0xE0),
        [FileFamily.DiskImage] = Windows.UI.Color.FromArgb(255, 0xF2, 0x9B, 0xD0),
        [FileFamily.System] = Windows.UI.Color.FromArgb(255, 0xB9, 0xD9, 0x3A),
        [FileFamily.Other] = Windows.UI.Color.FromArgb(255, 0x85, 0x8C, 0x97),
    };

    private static Windows.UI.Color FolderColor(int depth) => Windows.UI.Color.FromArgb((byte)(20 + (depth * 12)), 0x80, 0x80, 0x80);

    // Legend order before a scan; after a scan the families are listed by size (D-05).
    private static readonly FileFamily[] LegendOrder =
    [
        FileFamily.Video, FileFamily.Image, FileFamily.Audio, FileFamily.Archive, FileFamily.Document,
        FileFamily.Program, FileFamily.DiskImage, FileFamily.System, FileFamily.Other,
    ];

    /// <summary>
    /// Legend of the map. After a scan it doubles as the type breakdown (D-05):
    /// a bar split by file type, then each type with its size and share, largest first.
    /// </summary>
    private void BuildLegend()
    {
        TreemapLegend.Children.Clear();
        TypeBar.Children.Clear();
        TypeBar.ColumnDefinitions.Clear();

        var breakdown = ViewModel?.TypeBreakdown ?? [];
        TypeBar.Visibility = breakdown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TreemapLegend.ItemWidth = breakdown.Count > 0 ? 190 : 120;
        if (breakdown.Count == 0)
        {
            TreemapLegend.Children.Add(LegendItem(new Microsoft.UI.Xaml.Media.SolidColorBrush(FolderColor(2)), T("Folder")));
            foreach (var family in LegendOrder)
            {
                TreemapLegend.Children.Add(LegendItem(new Microsoft.UI.Xaml.Media.SolidColorBrush(FamilyColors[family]), DiskViewModel.FamilyLabel(family)));
            }

            return;
        }

        foreach (var share in breakdown)
        {
            var brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(FamilyColors[share.Family]);
            var label = DiskViewModel.FamilyLabel(share.Family);
            var percent = share.Share.ToString("P0", System.Globalization.CultureInfo.CurrentCulture);
            var detail = T("{0}: {1}, {2:N0} file(s), {3}", label, ByteSize.Format(share.Bytes), share.Files, percent);

            TypeBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(share.Share, 0.002), GridUnitType.Star) });
            var segment = new Microsoft.UI.Xaml.Shapes.Rectangle { Fill = brush };
            ToolTipService.SetToolTip(segment, detail);
            Grid.SetColumn(segment, TypeBar.ColumnDefinitions.Count - 1);
            TypeBar.Children.Add(segment);

            var item = LegendItem(brush, $"{label} {ByteSize.Format(share.Bytes)} · {percent}");
            ToolTipService.SetToolTip(item, detail);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, detail);
            TreemapLegend.Children.Add(item);
        }
    }

    private static StackPanel LegendItem(Microsoft.UI.Xaml.Media.Brush brush, string label)
    {
        var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        item.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 12, Height = 12, Fill = brush, VerticalAlignment = VerticalAlignment.Center });
        item.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center });
        return item;
    }

    /// <summary>Called by the view model owner when the tree changed (scan, deletion).</summary>
    public void DrawTreemap()
    {
        TreemapCanvas.Children.Clear();
        _tiles = ViewModel?.Root is { } root
            ? TreemapLayout.Build(root, TreemapCanvas.ActualWidth, TreemapCanvas.ActualHeight)
            : [];

        var folderStroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(90, 0, 0, 0));
        var ink = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x0A, 0x10, 0x19)); // on the map colours, same in both themes
        var brushes = FamilyColors.ToDictionary(kv => kv.Key, kv => new Microsoft.UI.Xaml.Media.SolidColorBrush(kv.Value));
        foreach (var tile in _tiles)
        {
            var isFolder = tile.Node.IsDirectory && tile.Node.HasChildren;
            var rect = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = tile.Width,
                Height = tile.Height,
                Fill = isFolder ? new Microsoft.UI.Xaml.Media.SolidColorBrush(FolderColor(tile.Depth)) : brushes[tile.Family],
                Stroke = folderStroke,
                StrokeThickness = isFolder ? 1 : 0.5,
                RadiusX = 3,
                RadiusY = 3,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(rect, tile.X);
            Canvas.SetTop(rect, tile.Y);
            TreemapCanvas.Children.Add(rect);

            // Large files carry their name; the others show it on hover.
            if (!isFolder && tile.Width >= 72 && tile.Height >= 26)
            {
                var name = new TextBlock
                {
                    Text = tile.Node.Name,
                    Width = tile.Width - 14,
                    FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = ink,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(name, tile.X + 7);
                Canvas.SetTop(name, tile.Y + 5);
                TreemapCanvas.Children.Add(name);
            }
        }

        UpdateHighlight();
    }

    // Selected line of the tree shown on the map. An item too small to be drawn
    // highlights its closest drawn parent folder.
    private void UpdateHighlight()
    {
        if (TreemapLayout.FindTile(_tiles, ViewModel?.SelectedRow?.Node) is not { } tile)
        {
            TreemapHighlight.Visibility = Visibility.Collapsed;
            return;
        }

        TreemapHighlight.Width = Math.Max(tile.Width, 6);
        TreemapHighlight.Height = Math.Max(tile.Height, 6);
        Canvas.SetLeft(TreemapHighlight, tile.X);
        Canvas.SetTop(TreemapHighlight, tile.Y);
        TreemapHighlight.Visibility = Visibility.Visible;
    }

    private void OnTreemapSizeChanged(object sender, SizeChangedEventArgs e) => DrawTreemap();

    private void OnTreemapPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(TreemapCanvas).Position;
        if (TreemapLayout.HitTest(_tiles, p.X, p.Y) is { } tile)
        {
            ShowTreemapInfo(tile.Node);
        }
    }

    private void OnTreemapPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _hoveredNode = null;
        TreemapInfo.Text = T("Hover the map to see a path, click to find it in the list.");
    }

    private DiskNode? _hoveredNode;
    private TextBlock? _infoProbe;

    // Size first (never trimmed), then the path shortened in the middle to fit on one line.
    private void ShowTreemapInfo(DiskNode node)
    {
        if (ReferenceEquals(node, _hoveredNode))
        {
            return;
        }

        _hoveredNode = node;
        var probe = _infoProbe ??= new TextBlock { Style = TreemapInfo.Style, TextWrapping = TextWrapping.NoWrap };
        var size = ByteSize.Format(node.Size);
        var path = PathShortener.Shorten(node.FullPath, candidate =>
        {
            probe.Text = $"{size} · {candidate}";
            probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            return probe.DesiredSize.Width <= TreemapCanvas.ActualWidth;
        });
        TreemapInfo.Text = $"{size} · {path}";
    }

    private void OnTreemapTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        var p = e.GetPosition(TreemapCanvas);
        if (TreemapLayout.HitTest(_tiles, p.X, p.Y) is { } tile)
        {
            ViewModel.Select(tile.Node);
        }
    }
}
