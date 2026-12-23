using HubWarden.Core.Files;
using HubWarden.Modules.Disk.Cleanup;

namespace HubWarden.Tests.Disk;

public class CleanupRunnerTests
{
    private static readonly DateTime InAMonth = DateTime.UtcNow.AddDays(30);

    /// <summary>Really removes the item, unless told to answer something else for that name.</summary>
    private sealed class FakeBin : IRecycleBinService
    {
        public Dictionary<string, RecycleOutcome> Answers { get; } = [];

        public List<string> Asked { get; } = [];

        public RecycleBinContent? Read() => null;

        public bool Empty() => throw new NotSupportedException();

        public void Open() => throw new NotSupportedException();

        public RecycleOutcome Move(string path)
        {
            Asked.Add(Path.GetFileName(path));
            if (Answers.TryGetValue(Path.GetFileName(path), out var answer))
            {
                return answer;
            }

            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
            else
            {
                File.Delete(path);
            }

            return RecycleOutcome.Recycled;
        }
    }

    private static CleanupCategory Category(string folder) => new("test", "Group", "Test", "Test.", [folder], TimeSpan.FromDays(7), true);

    private static async Task<IReadOnlyList<CleanupResult>> Scan(string folder) =>
        await CleanupScanner.ScanAsync([Category(folder)], InAMonth, null, TestContext.Current.CancellationToken);

    private static Task<CleanupOutcome> Run(IReadOnlyList<CleanupResult> selected, IRecycleBinService bin, CancellationToken? ct = null) =>
        CleanupRunner.RunAsync(selected, bin, InAMonth, null, ct ?? TestContext.Current.CancellationToken);

    [Fact]
    public async Task Moves_items_and_counts_the_ones_in_use_as_skipped()
    {
        using var t = new TempTree();
        t.File("app/a.bin", 100);
        t.File("app/b.bin", 100);
        var locked = t.File("locked.tmp", 30);
        var bin = new FakeBin { Answers = { ["locked.tmp"] = RecycleOutcome.Failed } };

        var outcome = await Run(await Scan(t.Root), bin);

        Assert.Equal((200, 2, 30, 1), (outcome.MovedBytes, outcome.MovedFiles, outcome.SkippedBytes, outcome.SkippedFiles));
        Assert.False(outcome.Cancelled);
        Assert.False(Directory.Exists(Path.Join(t.Root, "app")));
        Assert.True(File.Exists(locked));
        Assert.True(Directory.Exists(t.Root));
    }

    [Fact]
    public async Task An_item_used_again_since_the_scan_is_left_alone()
    {
        using var t = new TempTree();
        var file = t.File("app/a.bin", 100);
        var scan = await Scan(t.Root);
        File.SetLastWriteTimeUtc(file, InAMonth);
        var bin = new FakeBin();

        var outcome = await Run(scan, bin);

        Assert.Empty(bin.Asked);
        Assert.Equal(1, outcome.SkippedFiles);
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData("documents/thesis.docx")] // Another folder.
    [InlineData("temp/app/a.bin")] // Deeper than the clean-up folder.
    [InlineData("temp/../documents/thesis.docx")] // Climbs out of it.
    [InlineData("temp")] // The clean-up folder itself.
    public async Task Never_touches_anything_outside_the_category_folder(string relative)
    {
        using var t = new TempTree();
        t.File("documents/thesis.docx", 10);
        t.File("temp/app/a.bin", 10);
        var forged = new CleanupItem(t.Root + "/" + relative, false, 10, 1, DateTime.UtcNow);
        var bin = new FakeBin();

        var outcome = await Run([new CleanupResult(Category(Path.Join(t.Root, "temp")), [forged], 0)], bin);

        Assert.Empty(bin.Asked);
        Assert.Equal(1, outcome.SkippedFiles);
    }

    [Fact]
    public async Task Refusing_a_permanent_deletion_stops_everything()
    {
        using var t = new TempTree();
        t.File("huge.bin", 500);
        var next = t.File("next.bin", 10);
        var bin = new FakeBin { Answers = { ["huge.bin"] = RecycleOutcome.Cancelled } };

        var outcome = await Run(await Scan(t.Root), bin);

        Assert.True(outcome.Cancelled);
        Assert.Equal(["huge.bin"], bin.Asked);
        Assert.True(File.Exists(next));
    }

    [Fact]
    public async Task Stopping_reports_what_was_done_instead_of_failing()
    {
        using var t = new TempTree();
        t.File("a.bin", 10);
        var scan = await Scan(t.Root);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var bin = new FakeBin();

        var outcome = await Run(scan, bin, cts.Token);

        Assert.True(outcome.Cancelled);
        Assert.Equal(0, outcome.MovedFiles);
        Assert.Empty(bin.Asked);
    }

    [Fact]
    public async Task Item_already_gone_is_not_reported()
    {
        using var t = new TempTree();
        var file = t.File("a.bin", 10);
        var scan = await Scan(t.Root);
        File.Delete(file);

        var outcome = await Run(scan, new FakeBin());

        Assert.Equal((0, 0), (outcome.MovedFiles, outcome.SkippedFiles));
    }
}
