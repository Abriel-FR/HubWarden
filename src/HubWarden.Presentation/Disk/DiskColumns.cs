using CommunityToolkit.Mvvm.ComponentModel;

namespace HubWarden.Presentation.Disk;

/// <summary>
/// Columns of the size tree that fit in the list. When the list gets narrower (window, zoom or splitter),
/// they are hidden one step at a time so the name keeps its room: modified date, share gauge, share %, then
/// number of files (order chosen by the client). Name and size are always shown.
/// </summary>
public sealed class DiskColumns : ObservableObject
{
    // Width of each column, left margin included. Keep in sync with the column widths in DiskPage.xaml.
    private const double Size = 92;
    private const double Gauge = 72;
    private const double Percent = 64;
    private const double Files = 92;
    private const double Modified = 142;

    /// <summary>Room kept for the name (arrow and icon included) before a column is allowed in.</summary>
    public const double MinName = 180;

    /// <summary>List widths from which each column is shown.</summary>
    public const double FilesFrom = MinName + Size + Files;
    public const double PercentFrom = FilesFrom + Percent;
    public const double GaugeFrom = PercentFrom + Gauge;

    /// <summary>The date also leaves 60 px more to the name: it is the least useful column.</summary>
    public const double ModifiedFrom = GaugeFrom + Modified + 60;

    private bool _showFiles = true;
    private bool _showPercent = true;
    private bool _showGauge = true;
    private bool _showModified = true;

    public bool ShowFiles
    {
        get => _showFiles;
        private set => SetProperty(ref _showFiles, value);
    }

    public bool ShowPercent
    {
        get => _showPercent;
        private set => SetProperty(ref _showPercent, value);
    }

    public bool ShowGauge
    {
        get => _showGauge;
        private set => SetProperty(ref _showGauge, value);
    }

    public bool ShowModified
    {
        get => _showModified;
        private set => SetProperty(ref _showModified, value);
    }

    /// <summary>Picks the columns for this width (room for one line, list padding excluded).</summary>
    public void Fit(double width)
    {
        // Not measured yet (page hidden): keep the current columns.
        if (width <= 0)
        {
            return;
        }

        ShowModified = width >= ModifiedFrom;
        ShowGauge = width >= GaugeFrom;
        ShowPercent = width >= PercentFrom;
        ShowFiles = width >= FilesFrom;
    }
}
