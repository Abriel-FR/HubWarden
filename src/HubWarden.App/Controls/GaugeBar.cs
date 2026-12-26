using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HubWarden.App.Controls;

/// <summary>
/// Flat rounded gauge (drive cards, share column of the Storage tab). Background = track, Fill = filled part.
/// Lighter than a ProgressBar, whose track is always a 1 px line.
/// </summary>
public sealed partial class GaugeBar : Grid
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(GaugeBar), new PropertyMetadata(0.0, (d, _) => ((GaugeBar)d).UpdateColumns()));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(GaugeBar), new PropertyMetadata(null, (d, e) => ((GaugeBar)d)._fill.Background = (Brush)e.NewValue));

    private readonly Border _fill = new() { CornerRadius = new CornerRadius(3) };
    private readonly ColumnDefinition _filled = new();
    private readonly ColumnDefinition _rest = new();

    public GaugeBar()
    {
        Height = 6;
        CornerRadius = new CornerRadius(3);
        ColumnDefinitions.Add(_filled);
        ColumnDefinitions.Add(_rest);
        Children.Add(_fill);
        UpdateColumns();
    }

    /// <summary>Filled part, 0 to 100.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    private void UpdateColumns()
    {
        var value = double.IsFinite(Value) ? Math.Clamp(Value, 0, 100) : 0;
        _filled.Width = new GridLength(value, GridUnitType.Star);
        _rest.Width = new GridLength(100 - value, GridUnitType.Star);
    }
}
