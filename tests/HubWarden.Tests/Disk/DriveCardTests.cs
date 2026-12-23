using HubWarden.Core.Health;
using HubWarden.Modules.Disk;
using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public class DriveCardTests
{
    private static readonly DriveSummary C = new(@"C:\", "System", "NTFS", 1000, 400, IsFixed: true);
    private static readonly DriveSummary E = new(@"E:\", "Key", "FAT32", 1000, 400, IsFixed: false);

    private static DriveHealth Nvme(NvmeWarnings warnings = NvmeWarnings.None, int wear = 7, int? celsius = 41) =>
        new("Fast SSD", DriveBus.Nvme, true, WindowsDriveVerdict.Healthy, new NvmeHealthLog(warnings, celsius, 100, 10, wear, 24.576e12, 8214, 0));

    private static DriveHealth Sata(WindowsDriveVerdict verdict) => new("Big disk", DriveBus.Sata, false, verdict, null);

    private sealed class Reader(Func<IReadOnlyList<string>, IReadOnlyDictionary<string, DriveHealth>> read) : IDriveHealthReader
    {
        public IReadOnlyDictionary<string, DriveHealth> Read(IReadOnlyList<string> roots) => read(roots);
    }

    private static DiskViewModel Vm(IDriveHealthReader reader) =>
        new(() => [C, E], (_, _, _, _) => Task.FromException<DiskNode>(new IOException()), health: reader);

    [Fact]
    public async Task Cards_get_the_health_of_their_drive_and_keep_the_selection()
    {
        var vm = Vm(new Reader(_ => new Dictionary<string, DriveHealth> { [@"C:\"] = Nvme() }));
        var card = vm.SelectedCard;
        Assert.NotNull(card);
        Assert.False(card.HasHealth);

        await vm.RefreshHealthAsync();

        Assert.Same(card, vm.SelectedCard);
        Assert.Equal("Healthy · 41 °C", card.HealthLine);
        Assert.Equal("Good", card.HealthKind);
        Assert.Equal(6, card.HealthFacts.Count);
        Assert.Equal("Health not reported", vm.Cards[1].HealthLine);

        vm.Folder = @"C:\Users";
        Assert.Null(vm.SelectedCard);
    }

    [Fact]
    public async Task A_failing_reader_leaves_the_cards_without_a_health_line()
    {
        var vm = Vm(new Reader(_ => throw new InvalidOperationException()));
        await vm.RefreshHealthAsync();
        Assert.All(vm.Cards, c => Assert.False(c.HasHealth));
    }

    [Fact]
    public void Lines_show_the_value_that_matters()
    {
        Assert.Equal("Worth watching · 92 % worn", DriveHealthText.Line(Nvme(wear: 92)));
        Assert.Equal("Worth watching · 78 °C", DriveHealthText.Line(Nvme(NvmeWarnings.Temperature, celsius: 78)));
        Assert.Equal("Back up your files now", DriveHealthText.Line(Nvme(NvmeWarnings.ReadOnly)));
        Assert.Equal("Healthy", DriveHealthText.Line(Sata(WindowsDriveVerdict.Healthy)));
        Assert.Equal("Healthy", DriveHealthText.Line(Nvme(celsius: null)));
    }

    [Fact]
    public void Details_name_the_source_and_stay_empty_without_a_log()
    {
        Assert.Empty(DriveHealthText.Facts(Sata(WindowsDriveVerdict.Healthy)));
        Assert.Equal("Big disk · SATA hard drive", DriveHealthText.DriveName(Sata(WindowsDriveVerdict.Healthy)));
        Assert.StartsWith("Windows reports a serious problem", DriveHealthText.Advice(Sata(WindowsDriveVerdict.Unhealthy)), StringComparison.Ordinal);
        Assert.StartsWith("The drive reports a serious problem", DriveHealthText.Advice(Nvme(NvmeWarnings.ReliabilityDegraded)), StringComparison.Ordinal);
        Assert.Contains("no longer accepts changes", DriveHealthText.Advice(Nvme(NvmeWarnings.ReadOnly)), StringComparison.Ordinal);
    }
}
