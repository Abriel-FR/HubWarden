using HubWarden.Modules.Disk.Cleanup;

namespace HubWarden.Tests.Disk;

public class CleanupScannerTests
{
    // Creation dates cannot be set on Linux: files are created now, and "now" is moved forward instead.
    private static readonly DateTime InAMonth = DateTime.UtcNow.AddDays(30);

    private static CleanupCategory Category(params string[] folders) =>
        new("test", "Group", "Test", "Test.", folders, TimeSpan.FromDays(7), true);

    private static async Task<CleanupResult> Scan(CleanupCategory category, DateTime now) =>
        Assert.Single(await CleanupScanner.ScanAsync([category], now, null, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Lists_old_items_largest_first_and_changes_nothing()
    {
        using var t = new TempTree();
        var small = t.File("small.tmp", 10);
        t.File("setup/a.bin", 100);
        t.File("setup/deep/b.bin", 200);

        var result = await Scan(Category(t.Root), InAMonth);

        Assert.Equal([Path.Join(t.Root, "setup"), small], result.Items.Select(i => i.Path));
        Assert.True(result.Items[0].IsDirectory);
        Assert.Equal((310, 3), (result.Size, result.FileCount));
        Assert.Equal(0, result.KeptBytes);
        Assert.True(File.Exists(small));
        Assert.True(File.Exists(Path.Join(t.Root, "setup", "deep", "b.bin")));
    }

    [Fact]
    public async Task Recent_items_are_kept()
    {
        using var t = new TempTree();
        t.File("new.tmp", 50);

        var result = await Scan(Category(t.Root), DateTime.UtcNow);

        Assert.Empty(result.Items);
        Assert.Equal(50, result.KeptBytes);
    }

    [Fact]
    public async Task One_recent_file_keeps_the_whole_folder()
    {
        using var t = new TempTree();
        t.File("app/old.bin", 100);
        var recent = t.File("app/deep/recent.bin", 5);
        File.SetLastWriteTimeUtc(recent, InAMonth.AddDays(-1));

        var result = await Scan(Category(t.Root), InAMonth);

        Assert.Empty(result.Items);
        Assert.Equal(105, result.KeptBytes);
    }

    [Fact]
    public async Task An_old_modified_date_is_not_enough_when_the_file_was_just_created()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux reports the oldest date as the creation date.");
        using var t = new TempTree();
        File.SetLastWriteTimeUtc(t.File("unpacked.dll", 10), DateTime.UtcNow.AddYears(-3));

        Assert.Empty((await Scan(Category(t.Root), DateTime.UtcNow)).Items);
    }

    [Fact]
    public async Task Links_are_never_followed_and_keep_their_folder()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating a symbolic link needs admin rights on Windows.");
        using var outside = new TempTree();
        outside.File("documents/thesis.docx", 1000);
        using var t = new TempTree();
        t.File("app/cache.bin", 10);
        Directory.CreateSymbolicLink(Path.Join(t.Root, "app", "link"), outside.Root);
        Directory.CreateSymbolicLink(Path.Join(t.Root, "direct"), outside.Root);

        var result = await Scan(Category(t.Root), InAMonth);

        Assert.Empty(result.Items);
        Assert.Equal(10, result.KeptBytes);

        // Same when the clean-up folder itself is a link.
        Assert.Empty((await Scan(Category(Path.Join(t.Root, "direct")), InAMonth)).Items);
    }

    [Fact]
    public async Task Missing_folder_is_simply_empty()
    {
        using var t = new TempTree();

        var result = await Scan(Category(Path.Join(t.Root, "not-here")), InAMonth);

        Assert.Empty(result.Items);
    }

    [Fact]
    public void Inspect_sees_a_change_made_after_the_scan()
    {
        using var t = new TempTree();
        var file = t.File("app/a.bin", 10);
        var folder = Path.Join(t.Root, "app");
        var cutoff = InAMonth.AddDays(-7);
        Assert.Equal(10, CleanupScanner.Inspect(folder, cutoff, CancellationToken.None)?.Size);

        File.SetLastWriteTimeUtc(file, InAMonth);

        Assert.Null(CleanupScanner.Inspect(folder, cutoff, CancellationToken.None));
        Assert.Null(CleanupScanner.Inspect(Path.Join(t.Root, "gone"), cutoff, CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        using var t = new TempTree();
        t.File("x.tmp", 10);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CleanupScanner.ScanAsync([Category(t.Root)], InAMonth, null, cts.Token));
    }

    [Fact]
    public void Catalog_only_holds_known_cache_folders_of_the_user()
    {
        var profile = Path.Join(Path.GetTempPath(), "Alex");
        var appData = Path.Join(profile, "AppData");
        var catalog = CleanupCatalog.Create(Path.Join(appData, "Local"), profile);

        Assert.Equal(catalog.Count, catalog.Select(c => c.Id).Distinct().Count());
        Assert.All(catalog.SelectMany(c => c.Folders), f =>
        {
            Assert.StartsWith(appData + Path.DirectorySeparatorChar, f, StringComparison.Ordinal);
            Assert.True(Path.GetRelativePath(appData, f).Split(Path.DirectorySeparatorChar).Length >= 2, f);
            Assert.DoesNotContain("User Data", f, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(catalog.Where(c => c.SelectedByDefault), c => Assert.Equal(TimeSpan.FromDays(7), c.MinimumAge));
        Assert.All(catalog.Where(c => c.Group == CleanupCatalog.GraphicsGroup), c => Assert.False(c.SelectedByDefault));
    }

    [Fact]
    public void Catalog_is_empty_without_a_full_path() => Assert.Empty(CleanupCatalog.Create("", ""));
}
