using HubWarden.Core.Files;
using HubWarden.Modules.Disk;
using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public class DiskViewModelTests
{
    private static readonly DriveSummary C = new(@"C:\", "System", "NTFS", 1000, 400, IsFixed: true);

    [Fact]
    public async Task Drive_scan_passes_used_space_and_shows_top_level_rows()
    {
        using var t = new TempTree();
        t.File("a/x.bin", 100);
        t.File("b.bin", 10);
        long? expected = null;
        var vm = new DiskViewModel(() => [C], (_, exp, p, ct) =>
        {
            expected = exp;
            return DiskScanner.ScanAsync(t.Root, null, p, ct);
        });

        Assert.Equal(C, vm.SelectedDrive);
        await vm.ScanCommand.ExecuteAsync(null);

        Assert.Equal(600, expected);
        Assert.Equal(["a", "b.bin"], vm.Rows.Select(r => r.Name));
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task Folder_scan_takes_precedence_and_has_no_expected_size()
    {
        string? target = null;
        long? expected = 1;
        var vm = new DiskViewModel(() => [C], (path, exp, _, _) =>
        {
            target = path;
            expected = exp;
            return Task.FromException<DiskNode>(new IOException("boom"));
        });

        vm.Folder = @"D:\Photos";
        await vm.ScanCommand.ExecuteAsync(null);

        Assert.Equal(@"D:\Photos", target);
        Assert.Null(expected);
        Assert.True(vm.HasError);
        Assert.Contains("boom", vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_a_drive_clears_the_folder()
    {
        var vm = new DiskViewModel(() => [C], (_, _, _, _) => Task.FromException<DiskNode>(new InvalidOperationException()))
        {
            Folder = @"C:\Users",
        };
        vm.SelectedDrive = C;
        Assert.Null(vm.Folder);
        Assert.Equal(@"C:\", vm.ScanTarget);
    }
}

public class DiskTreeTests
{
    private static async Task<DiskViewModel> ScannedAsync(TempTree t)
    {
        var drive = new DriveSummary(t.Root, "", "", 0, 0, true);
        var vm = new DiskViewModel(() => [drive], (path, _, p, ct) => DiskScanner.ScanAsync(path, null, p, ct));
        await vm.ScanCommand.ExecuteAsync(null);
        return vm;
    }

    [Fact]
    public async Task Expand_and_collapse_insert_and_remove_children()
    {
        using var t = new TempTree();
        t.File("a/b/c.bin", 30);
        t.File("a/d.bin", 20);
        t.File("z.bin", 1);
        var vm = await ScannedAsync(t);

        vm.ToggleCommand.Execute(vm.Rows[0]);
        Assert.Equal(["a", "b", "d.bin", "z.bin"], vm.Rows.Select(r => r.Name));
        Assert.Equal(1, vm.Rows[1].Depth);

        vm.ToggleCommand.Execute(vm.Rows[1]);
        Assert.Equal(["a", "b", "c.bin", "d.bin", "z.bin"], vm.Rows.Select(r => r.Name));

        vm.ToggleCommand.Execute(vm.Rows[0]);
        Assert.Equal(["a", "z.bin"], vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public async Task Sorting_keeps_expanded_folders_open_and_flips_on_second_click()
    {
        using var t = new TempTree();
        t.File("a/x.bin", 5);
        t.File("a/y.bin", 50);
        t.File("b.bin", 100);
        var vm = await ScannedAsync(t);
        vm.ToggleCommand.Execute(vm.Rows.Single(r => r.Name == "a"));

        vm.SortCommand.Execute("Name");
        Assert.Equal(["a", "x.bin", "y.bin", "b.bin"], vm.Rows.Select(r => r.Name));

        vm.SortCommand.Execute("Name");
        Assert.Equal(["b.bin", "a", "y.bin", "x.bin"], vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public async Task Select_opens_parents()
    {
        using var t = new TempTree();
        t.File("a/b/c.bin", 30);
        var vm = await ScannedAsync(t);
        var c = vm.Root!.Children[0].Children[0].Children[0];

        vm.Select(c);

        Assert.Equal(["a", "b", "c.bin"], vm.Rows.Select(r => r.Name));
        Assert.Same(c, vm.SelectedRow?.Node);
    }
}

public class DiskRecycleTests
{
    private sealed class FakeShell(RecycleOutcome outcome) : HubWarden.Core.Files.IShellFileService
    {
        public List<string> Recycled { get; } = [];

        public void OpenDocument(string path) => throw new NotSupportedException();

        public void Reveal(string path)
        {
        }

        public HubWarden.Core.Files.RecycleResult MoveToRecycleBin(string path)
        {
            Recycled.Add(path);
            return new(outcome, outcome.ToString());
        }
    }

    private static async Task<(DiskViewModel Vm, FakeShell Shell)> ScannedAsync(TempTree t, RecycleOutcome outcome, ProtectedPaths? rules = null)
    {
        var shell = new FakeShell(outcome);
        var drive = new DriveSummary(t.Root, "", "", 0, 0, true);
        var vm = new DiskViewModel(() => [drive], (path, _, p, ct) => DiskScanner.ScanAsync(path, null, p, ct), shell, rules);
        await vm.ScanCommand.ExecuteAsync(null);
        return (vm, shell);
    }

    [Fact]
    public async Task Confirmed_recycle_removes_the_item_and_updates_totals()
    {
        using var t = new TempTree();
        t.File("a/big.bin", 100);
        t.File("a/small.bin", 10);
        var (vm, shell) = await ScannedAsync(t, RecycleOutcome.Recycled);
        var changed = false;
        vm.TreeChanged += (_, _) => changed = true;
        vm.ConfirmRecycleAsync = _ => Task.FromResult(true);
        vm.ToggleCommand.Execute(vm.Rows[0]);

        await vm.RecycleCommand.ExecuteAsync(vm.Rows.Single(r => r.Name == "big.bin"));

        Assert.Equal([Path.Join(t.Root, "a", "big.bin")], shell.Recycled);
        Assert.Equal(10, vm.Root!.Size);
        Assert.Equal(["a", "small.bin"], vm.Rows.Select(r => r.Name));
        Assert.True(changed);
    }

    [Fact]
    public async Task Nothing_happens_without_confirmation_or_when_cancelled_in_windows()
    {
        using var t = new TempTree();
        t.File("a.bin", 100);
        var (vm, shell) = await ScannedAsync(t, RecycleOutcome.Cancelled);

        await vm.RecycleCommand.ExecuteAsync(vm.Rows[0]); // no confirmation handler
        Assert.Empty(shell.Recycled);

        vm.ConfirmRecycleAsync = _ => Task.FromResult(true);
        await vm.RecycleCommand.ExecuteAsync(vm.Rows[0]);
        Assert.Single(shell.Recycled);
        Assert.Equal(100, vm.Root!.Size);
    }

    [Fact]
    public async Task Protected_items_are_never_sent()
    {
        using var t = new TempTree();
        t.File("keep/a.bin", 100);
        var rules = new ProtectedPaths([Path.Join(t.Root, "keep")], []);
        var (vm, shell) = await ScannedAsync(t, RecycleOutcome.Recycled, rules);
        vm.ConfirmRecycleAsync = _ => Task.FromResult(true);

        Assert.NotNull(vm.ProtectionReason(vm.Rows[0]));
        await vm.RecycleCommand.ExecuteAsync(vm.Rows[0]);

        Assert.Empty(shell.Recycled);
    }

    [Fact]
    public async Task Analyze_this_folder_scans_the_line_then_up_one_level_goes_back_to_the_drive()
    {
        using var t = new TempTree();
        t.File("a/b/x.bin", 100);
        var drive = new DriveSummary(t.Root, "", "", 1000, 400, true);
        var targets = new List<string>();
        var vm = new DiskViewModel(() => [drive], (path, _, p, ct) =>
        {
            targets.Add(path);
            return DiskScanner.ScanAsync(path, null, p, ct);
        });

        await vm.ScanCommand.ExecuteAsync(null);
        var folderA = vm.Rows.Single(r => r.Name == "a");
        Assert.True(folderA.CanAnalyze);

        await vm.AnalyzeFolderCommand.ExecuteAsync(folderA);
        Assert.Equal(folderA.FullPath, vm.ScanTarget);
        Assert.Equal(["b"], vm.Rows.Select(r => r.Name));

        await vm.AnalyzeFolderCommand.ExecuteAsync(vm.Rows.Single());
        Assert.EndsWith("b", vm.ScanTarget, StringComparison.Ordinal);

        await vm.UpOneLevelCommand.ExecuteAsync(null);
        Assert.Equal(folderA.FullPath, vm.ScanTarget);

        await vm.UpOneLevelCommand.ExecuteAsync(null);
        Assert.Null(vm.Folder);
        Assert.Equal(drive, vm.SelectedDrive);
        Assert.Equal(5, targets.Count);
    }

    [Fact]
    public async Task Files_cannot_be_analyzed_alone()
    {
        using var t = new TempTree();
        t.File("f.bin", 10);
        var root = await DiskScanner.ScanAsync(t.Root, null, null, TestContext.Current.CancellationToken);

        Assert.False(new DiskRowViewModel(root.Children.Single(), 0).CanAnalyze);
        Assert.True(new DiskRowViewModel(root, 0).CanAnalyze);
    }
}
