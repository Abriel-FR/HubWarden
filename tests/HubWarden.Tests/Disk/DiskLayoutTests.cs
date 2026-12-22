using HubWarden.Modules.Disk;
using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public sealed class DiskLayoutTests
{
    [Fact]
    public void Narrower_list_hides_columns_in_the_agreed_order()
    {
        var steps = new List<string>();
        var columns = new DiskColumns();
        for (var width = 1000; width >= 100; width--)
        {
            columns.Fit(width);
            var shown = string.Join(' ', new[]
            {
                columns.ShowModified ? "modified" : null,
                columns.ShowGauge ? "gauge" : null,
                columns.ShowPercent ? "percent" : null,
                columns.ShowFiles ? "files" : null,
            }.Where(c => c is not null));
            if (steps.Count == 0 || steps[^1] != shown)
            {
                steps.Add(shown);
            }
        }

        Assert.Equal(["modified gauge percent files", "gauge percent files", "percent files", "files", ""], steps);
    }

    [Fact]
    public void Columns_come_back_when_the_list_widens_and_a_hidden_page_changes_nothing()
    {
        var columns = new DiskColumns();
        columns.Fit(300);
        columns.Fit(0);
        Assert.False(columns.ShowFiles);

        columns.Fit(DiskColumns.GaugeFrom);
        Assert.True(columns.ShowGauge);
        Assert.False(columns.ShowModified);
    }

    [Theory]
    [InlineData(1000, 3, 322)] // three equal cards and two gaps
    [InlineData(1600, 1, 520)] // a single drive does not stretch over the whole page
    [InlineData(500, 3, 242)] // two per row, the third one below
    [InlineData(150, 2, 150)] // tiny page: never wider than the row
    [InlineData(0, 3, 220)]
    public void Drive_cards_share_the_row(double available, int count, double expected) =>
        Assert.Equal(expected, DriveCardLayout.CardWidth(available, count));

    [Fact]
    public async Task Scan_button_says_rescan_only_for_the_result_on_screen()
    {
        using var t = new TempTree();
        t.File("a/x.bin", 100);
        var drive = new DriveSummary(t.Root, "", "", 0, 0, true);
        var vm = new DiskViewModel(() => [drive], (path, _, p, ct) => DiskScanner.ScanAsync(path, null, p, ct));
        Assert.Equal("Scan", vm.ScanLabel);

        await vm.ScanCommand.ExecuteAsync(null);
        Assert.Equal("Rescan", vm.ScanLabel);

        vm.Folder = Path.Join(t.Root, "a");
        Assert.Equal("Scan", vm.ScanLabel);
    }

    [Fact]
    public void Drive_card_shows_used_space_and_flags_removable_drives()
    {
        var gb = 1024L * 1024 * 1024;
        var drive = new DriveSummary(@"D:\", "Data", "NTFS", 100 * gb, 38 * gb, true);

        Assert.Equal("62 % full", drive.StatusText);
        Assert.Equal($"{ByteSize.Format(62 * gb)} / {ByteSize.Format(100 * gb)}", drive.UsedText);
        Assert.StartsWith("Removable", (drive with { IsFixed = false }).StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deep_lines_are_indented_less()
    {
        using var t = new TempTree();
        var node = await DiskScanner.ScanAsync(t.Root, null, null, TestContext.Current.CancellationToken);
        Assert.Equal(96, new DiskRowViewModel(node, 6).IndentWidth);
        Assert.Equal(112, new DiskRowViewModel(node, 10).IndentWidth);
    }
}
