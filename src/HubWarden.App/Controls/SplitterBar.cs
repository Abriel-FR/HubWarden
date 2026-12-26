using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Controls;

/// <summary>
/// Vertical bar dragged left or right to share the width of two columns (Storage tab, D-12).
/// Mouse, touch and keyboard (Left / Right arrows when focused). Shows the left-right resize cursor.
/// While dragging, only the bar moves (a preview): the columns are resized once, on release,
/// so the treemap is not redrawn on every mouse move.
/// The visible grip is its content, set in XAML with the theme brushes; it takes the brand colour
/// while hovered or dragged.
/// </summary>
public sealed partial class SplitterBar : UserControl
{
    private const double KeyStep = 24;

    private readonly TranslateTransform _preview = new();
    private double _offset;
    private bool _dragging;
    private bool _hovered;
    private Brush? _gripBrush;

    public SplitterBar()
    {
        Width = 16;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ManipulationMode = ManipulationModes.TranslateX;
        RenderTransform = _preview;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        AutomationProperties.SetName(this, T("Resize the tree and the map"));
        ToolTipService.SetToolTip(this, T("Drag to resize (or Left / Right arrows)"));

        ManipulationStarted += (_, _) =>
        {
            _dragging = true;
            _offset = 0;
            UpdateGrip();
        };
        ManipulationDelta += (_, e) =>
        {
            _offset += e.Delta.Translation.X;
            _preview.X = ClampOffset?.Invoke(_offset) ?? _offset;
        };
        ManipulationCompleted += (_, _) =>
        {
            var moved = _preview.X;
            _preview.X = 0;
            _offset = 0;
            _dragging = false;
            UpdateGrip();
            Moved?.Invoke(this, moved);
            Committed?.Invoke(this, EventArgs.Empty);
        };
        PointerEntered += (_, _) =>
        {
            _hovered = true;
            UpdateGrip();
        };
        PointerExited += (_, _) =>
        {
            _hovered = false;
            UpdateGrip();
        };
        KeyDown += OnKeyDown;
    }

    /// <summary>The bar moved by this many pixels (negative = left). Raised on release, not while dragging.</summary>
    public event EventHandler<double>? Moved;

    /// <summary>The drag or key press is over: time to save the new size.</summary>
    public event EventHandler? Committed;

    /// <summary>Keeps the drag preview within the limits the page allows (pixels in, pixels out).</summary>
    public Func<double, double>? ClampOffset { get; set; }

    private void UpdateGrip()
    {
        if (Content is not Shape grip)
        {
            return;
        }

        _gripBrush ??= grip.Fill;
        grip.Fill = (_dragging || _hovered)
            && Application.Current.Resources.TryGetValue("HwBrandBrush", out var brand) && brand is Brush accent
            ? accent
            : _gripBrush;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        double? delta = e.Key switch
        {
            VirtualKey.Left => -KeyStep,
            VirtualKey.Right => KeyStep,
            _ => null,
        };
        if (delta is { } step)
        {
            Moved?.Invoke(this, step);
            Committed?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }
}
