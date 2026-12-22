using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public sealed class DiskSplitTests
{
    [Fact]
    public void Move_follows_the_pointer_and_stays_within_bounds()
    {
        Assert.Equal(0.7, DiskSplit.Move(0.6, 100, 1000), 3);
        Assert.Equal(0.5, DiskSplit.Move(0.6, -100, 1000), 3);
        Assert.Equal(DiskSplit.Max, DiskSplit.Move(0.6, 5000, 1000));
        Assert.Equal(DiskSplit.Min, DiskSplit.Move(0.6, -5000, 1000));
        Assert.Equal(0.6, DiskSplit.Move(0.6, 50, 0));
    }

    [Theory]
    [InlineData(0.6, 1000, 0.6)]
    [InlineData(0.25, 800, 0.4)] // list kept at 320 px
    [InlineData(0.8, 800, 0.725)] // map kept at 220 px
    [InlineData(0.25, 300, 0.667)]
    [InlineData(0.6, 0, 0.6)]
    public void Drawn_share_respects_the_minimum_widths(double share, double total, double expected) =>
        Assert.Equal(expected, DiskSplit.Fit(share, total), 3);

    [Fact]
    public void Saved_share_is_read_back_and_bad_files_give_the_default()
    {
        var dir = Path.Join(Path.GetTempPath(), "hw-split-" + Guid.NewGuid().ToString("N"));
        var path = Path.Join(dir, "disk-split.txt");
        try
        {
            Assert.Equal(DiskSplit.Default, DiskSplit.Load(path));

            DiskSplit.Save(path, 0.42);
            Assert.Equal(0.42, DiskSplit.Load(path));

            File.WriteAllText(path, "not a number");
            Assert.Equal(DiskSplit.Default, DiskSplit.Load(path));

            File.WriteAllText(path, "NaN");
            Assert.Equal(DiskSplit.Default, DiskSplit.Load(path));

            File.WriteAllText(path, "3");
            Assert.Equal(DiskSplit.Max, DiskSplit.Load(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
