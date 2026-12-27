using HubWarden.Presentation.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace HubWarden.App.Controls;

/// <summary>Health ring of the home page: one sector per area, wired to a chip that carries the score.</summary>
public sealed partial class HealthChip : UserControl
{
    private const double Centre = 210;
    private const double Radius = 168;
    private const double Sweep = 66; // five sectors of 72 degrees, 6 of them left empty

    public static readonly DependencyProperty AreasProperty =
        DependencyProperty.Register(nameof(Areas), typeof(object), typeof(HealthChip), new PropertyMetadata(null, (d, _) => ((HealthChip)d).Draw()));

    /// <summary>Id of the area to bring out (its row is under the pointer or has the focus); empty = none.</summary>
    public static readonly DependencyProperty HighlightProperty =
        DependencyProperty.Register(nameof(Highlight), typeof(string), typeof(HealthChip), new PropertyMetadata(string.Empty, (d, _) => ((HealthChip)d).Draw()));

    public static readonly DependencyProperty ScoreTextProperty =
        DependencyProperty.Register(nameof(ScoreText), typeof(string), typeof(HealthChip), new PropertyMetadata("–"));

    public static readonly DependencyProperty StateProperty =
        DependencyProperty.Register(nameof(State), typeof(string), typeof(HealthChip), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty KindProperty =
        DependencyProperty.Register(nameof(Kind), typeof(string), typeof(HealthChip), new PropertyMetadata("Neutral"));

    public static readonly DependencyProperty CaptionProperty =
        DependencyProperty.Register(nameof(Caption), typeof(string), typeof(HealthChip), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsRunningProperty =
        DependencyProperty.Register(nameof(IsRunning), typeof(bool), typeof(HealthChip), new PropertyMetadata(false, (d, _) => ((HealthChip)d).UpdateCurrent()));

    private readonly Path[] _wires;
    private readonly Path[] _pulses;
    private readonly Path[] _arcs;

    public HealthChip()
    {
        InitializeComponent();
        _wires = [Wire0, Wire1, Wire2, Wire3, Wire4];
        _pulses = [Pulse0, Pulse1, Pulse2, Pulse3, Pulse4];
        _arcs = [Arc0, Arc1, Arc2, Arc3, Arc4];
        Mark.Source = new BitmapImage(new Uri(System.IO.Path.Join(AppContext.BaseDirectory, "Assets", "HubWarden-dark.png")));
        Loaded += (_, _) => UpdateCurrent();
        Unloaded += (_, _) => Current.Stop();
        Draw();
        UpdateCurrent();
    }

    /// <summary>The five <see cref="HomeArea"/>, clockwise from 12 o'clock.</summary>
    public object? Areas
    {
        get => GetValue(AreasProperty);
        set => SetValue(AreasProperty, value);
    }

    public string Highlight
    {
        get => (string)GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    public string ScoreText
    {
        get => (string)GetValue(ScoreTextProperty);
        set => SetValue(ScoreTextProperty, value);
    }

    public string State
    {
        get => (string)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    /// <summary>A check is running: current flows from the chip to the sectors.</summary>
    public bool IsRunning
    {
        get => (bool)GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    private void Draw()
    {
        var areas = Areas as IReadOnlyList<HomeArea> ?? [];
        for (var i = 0; i < _arcs.Length; i++)
        {
            var area = i < areas.Count ? areas[i] : null;
            var on = area is not null && area.Id == Highlight;
            var source = area?.Kind switch
            {
                "Good" => GoodSource,
                "Warning" => WarningSource,
                "Critical" => CriticalSource,
                _ => NeutralSource,
            };
            Paint(_wires[i], source);
            Paint(_arcs[i], source);
            _wires[i].StrokeThickness = on ? 5 : 2.5;
            _arcs[i].StrokeThickness = on ? 24 : 16;
            _arcs[i].Data = area?.Score is > 0 and var score ? Arc((i * 72.0) + 3, Sweep * Math.Min(score, 100) / 100.0) : null;
        }
    }

    private static void Paint(Path path, Rectangle source) =>
        path.SetBinding(Shape.StrokeProperty, new Binding { Source = source, Path = new PropertyPath(nameof(Rectangle.Fill)) });

    // Clockwise, in degrees from 12 o'clock.
    private static PathGeometry Arc(double start, double sweep)
    {
        static Point At(double degrees)
        {
            var angle = degrees * Math.PI / 180;
            return new Point(Centre + (Radius * Math.Sin(angle)), Centre - (Radius * Math.Cos(angle)));
        }

        var figure = new PathFigure { StartPoint = At(start), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment { Point = At(start + sweep), Size = new Size(Radius, Radius), SweepDirection = SweepDirection.Clockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    // Still when Windows is set to show no animation.
    private void UpdateCurrent()
    {
        var run = IsRunning && IsLoaded && new UISettings().AnimationsEnabled;
        foreach (var pulse in _pulses)
        {
            pulse.Visibility = run ? Visibility.Visible : Visibility.Collapsed;
        }

        if (run)
        {
            Current.Begin();
        }
        else
        {
            Current.Stop();
        }
    }
}
