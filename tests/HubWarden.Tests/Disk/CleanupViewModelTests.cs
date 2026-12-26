using HubWarden.Core.Files;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk.Cleanup;
using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public class CleanupViewModelTests
{
    private sealed class Later : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(30);
    }

    private sealed class FakeBin : IRecycleBinService
    {
        public int Moves { get; private set; }

        public RecycleBinContent? Content { get; set; }

        public List<string> Log { get; } = [];

        public RecycleBinContent? Read() => Content;

        public bool Empty()
        {
            Log.Add("empty");
            Content = new RecycleBinContent(0, 0);
            return true;
        }

        public void Open() => Log.Add("open");

        public RecycleOutcome Move(string path)
        {
            Moves++;
            Log.Add("move");
            File.Delete(path);
            return RecycleOutcome.Recycled;
        }
    }

    private sealed class FakeShell : IShellFileService
    {
        public string? Revealed { get; private set; }

        public void OpenDocument(string path) => throw new NotSupportedException();

        public void Reveal(string path) => Revealed = path;

        public RecycleResult MoveToRecycleBin(string path) => throw new NotSupportedException();
    }

    private sealed class Setup : IDisposable
    {
        public TempTree Tree { get; } = new();

        public FakeBin Bin { get; } = new();

        public FakeShell Shell { get; } = new();

        public string SettingsPath => Path.Join(Tree.Root, "settings.json");

        public CleanupViewModel Create()
        {
            CleanupCategory Type(string id, string group, bool on) => new(id, group, id, "Text.", [Path.Join(Tree.Root, id)], TimeSpan.FromDays(7), on);
            return new CleanupViewModel(
                [Type("temp", "Windows", true), Type("crash", "Windows", true), Type("nvidia", CleanupCatalog.GraphicsGroup, false), Type("amd", CleanupCatalog.GraphicsGroup, false)],
                Bin, Shell, new AppSettingsStore(SettingsPath), new Later());
        }

        public void Dispose() => Tree.Dispose();
    }

    [Fact]
    public async Task Shows_types_with_default_ticks_and_hides_absent_graphics_caches()
    {
        using var s = new Setup();
        s.Tree.File("temp/a.tmp", 2048);
        s.Tree.File("nvidia/shader.bin", 1024);
        var vm = s.Create();

        await vm.ShowAsync();

        Assert.Equal(["temp", "crash", "nvidia"], vm.Rows.Select(r => r.Title));
        Assert.Equal([true, true, false], vm.Rows.Select(r => r.IsSelected));
        Assert.Equal(["Windows", null, CleanupCatalog.GraphicsGroup], vm.Rows.Select(r => r.GroupHeader));
        Assert.Equal("temp", vm.SelectedRow?.Title);
        Assert.Equal("2.0 KB selected", vm.SelectedText);
        Assert.Equal("a.tmp", Assert.Single(vm.SelectedRow!.Largest).Name);
        Assert.Equal(0, s.Bin.Moves);
    }

    [Fact]
    public async Task Choices_are_remembered()
    {
        using var s = new Setup();
        s.Tree.File("temp/a.tmp", 10);
        s.Tree.File("nvidia/shader.bin", 10);
        var vm = s.Create();
        await vm.ShowAsync();
        vm.Rows[0].IsSelected = false;
        vm.Rows[2].IsSelected = true;

        var again = s.Create();
        await again.ShowAsync();

        Assert.Equal([false, true, true], again.Rows.Select(r => r.IsSelected));
    }

    [Fact]
    public async Task Unticking_everything_is_remembered_and_disables_the_button()
    {
        using var s = new Setup();
        s.Tree.File("temp/a.tmp", 10);
        var vm = s.Create();
        await vm.ShowAsync();
        Assert.True(vm.CleanCommand.CanExecute(null));
        foreach (var r in vm.Rows)
        {
            r.IsSelected = false;
        }

        Assert.False(vm.CleanCommand.CanExecute(null));
        var again = s.Create();
        await again.ShowAsync();
        Assert.All(again.Rows, r => Assert.False(r.IsSelected));
    }

    [Fact]
    public async Task Nothing_is_cleaned_without_a_yes()
    {
        using var s = new Setup();
        s.Tree.File("temp/a.tmp", 10);
        var vm = s.Create();
        await vm.ShowAsync();

        await vm.CleanCommand.ExecuteAsync(null); // Nobody to ask.
        vm.ConfirmAsync = _ => Task.FromResult(false);
        await vm.CleanCommand.ExecuteAsync(null);

        Assert.Equal(0, s.Bin.Moves);
        Assert.False(vm.HasResult);
    }

    [Fact]
    public async Task Cleans_only_ticked_types_then_analyzes_again()
    {
        using var s = new Setup();
        var temp = s.Tree.File("temp/a.tmp", 1024);
        var shader = s.Tree.File("nvidia/shader.bin", 10);
        var vm = s.Create();
        await vm.ShowAsync();
        string? asked = null;
        vm.ConfirmAsync = text =>
        {
            asked = text.Text;
            return Task.FromResult(true);
        };

        await vm.CleanCommand.ExecuteAsync(null);

        Assert.Contains("temp: 1.0 KB, 1 file(s)", asked, StringComparison.Ordinal);
        Assert.DoesNotContain("nvidia", asked, StringComparison.Ordinal);
        Assert.False(File.Exists(temp));
        Assert.True(File.Exists(shader));
        Assert.StartsWith("1.0 KB moved to the Recycle Bin.", vm.ResultMessage, StringComparison.Ordinal);
        Assert.Equal(0, vm.SelectedBytes);
        Assert.True(vm.IsIdle);
    }

    [Fact]
    public async Task Show_in_explorer_opens_the_folder_of_the_type()
    {
        using var s = new Setup();
        s.Tree.File("temp/a.tmp", 10);
        var vm = s.Create();
        await vm.ShowAsync();

        vm.RevealCommand.Execute(null);

        Assert.Equal(Path.Join(s.Tree.Root, "temp"), s.Shell.Revealed);
    }

    [Fact]
    public async Task Recycle_bin_is_emptied_first_and_its_tick_is_never_remembered()
    {
        using var s = new Setup();
        s.Tree.File("temp/a.tmp", 1024);
        s.Bin.Content = new RecycleBinContent(4096, 3);
        var vm = s.Create();
        await vm.ShowAsync();
        var bin = vm.Rows[^1];
        Assert.True(bin.IsRecycleBin);
        Assert.False(bin.IsSelected);
        bin.IsSelected = true;
        var again = s.Create();
        await again.ShowAsync();
        Assert.False(again.Rows[^1].IsSelected);

        CleanupQuestion? asked = null;
        vm.ConfirmAsync = q =>
        {
            asked = q;
            return Task.FromResult(true);
        };
        await vm.CleanCommand.ExecuteAsync(null);

        Assert.Equal(["empty", "move"], s.Bin.Log);
        Assert.Equal("Empty and clean up", asked?.Yes);
        Assert.Contains("Deleted for good", asked?.Text, StringComparison.Ordinal);
        Assert.StartsWith("Recycle Bin emptied, 4.0 KB freed. 1.0 KB moved", vm.ResultMessage, StringComparison.Ordinal);
        Assert.False(vm.Rows[^1].IsSelected);
    }

    [Fact]
    public async Task Emptying_the_bin_after_a_clean_up_asks_first()
    {
        using var s = new Setup();
        s.Bin.Content = new RecycleBinContent(4096, 3);
        var vm = s.Create();
        await vm.ShowAsync();
        Assert.True(vm.CanEmptyRecycleBin);

        var refreshed = 0;
        vm.SpaceFreed += (_, _) => refreshed++;
        vm.ConfirmAsync = _ => Task.FromResult(false);
        await vm.EmptyRecycleBinCommand.ExecuteAsync(null);
        Assert.Empty(s.Bin.Log);

        vm.ConfirmAsync = q => Task.FromResult(q.Yes == "Empty for good");
        await vm.EmptyRecycleBinCommand.ExecuteAsync(null);
        Assert.Equal(["empty"], s.Bin.Log);
        Assert.False(vm.CanEmptyRecycleBin);
        Assert.Equal(1, refreshed);
    }
}
