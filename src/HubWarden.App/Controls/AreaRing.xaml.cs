using System.ComponentModel;
using HubWarden.Presentation.Home;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace HubWarden.App.Controls;

/// <summary>Small health ring in the header of a tab. Same score and colour as the tab's sector on the home page.</summary>
public sealed partial class AreaRing : UserControl
{
    private const double Centre = 32;
    private const double Radius = 27;

    private readonly HomeViewModel _home = App.Services.GetRequiredService<HomeViewModel>();

    public AreaRing()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _home.PropertyChanged += OnHomeChanged;
            Draw();
        };
        Unloaded += (_, _) => _home.PropertyChanged -= OnHomeChanged;
    }

    /// <summary>Id of the tab ("disk", "drivers", "cve", "registry").</summary>
    public string Area { get; set; } = string.Empty;

    private void OnHomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The home page announces a new result with an empty name: everything it shows may have changed.
        if (string.IsNullOrEmpty(e.PropertyName))
        {
            Draw();
        }
    }

    private void Draw()
    {
        var areas = _home.Areas;
        for (var i = 0; i < areas.Count; i++)
        {
            var area = areas[i];
            if (area.Id != Area)
            {
                continue;
            }

            Score.Text = area.ScoreText;
            GoodArc.Data = area.Kind == "Good" ? Sector(i) : null;
            WarningArc.Data = area.Kind == "Warning" ? Sector(i) : null;
            CriticalArc.Data = area.Kind == "Critical" ? Sector(i) : null;
            NeutralArc.Data = area.Kind is not ("Good" or "Warning" or "Critical") ? Sector(i) : null;
            AutomationProperties.SetName(this, area.Spoken);
            ToolTipService.SetToolTip(this, $"{area.ScoreText} / 100 · {area.State}");
        }
    }

    private static PathGeometry Sector(int index)
    {
        static Point At(double degrees)
        {
            var angle = degrees * Math.PI / 180;
            return new Point(Centre + (Radius * Math.Sin(angle)), Centre - (Radius * Math.Cos(angle)));
        }

        var figure = new PathFigure { StartPoint = At((index * 72.0) + 5), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment { Point = At((index * 72.0) + 67), Size = new Size(Radius, Radius), SweepDirection = SweepDirection.Clockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }
}
