using HubWarden.Core.Files;
using HubWarden.Modules.Disk;
using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public class DuplicatesViewModelTests
{
    private sealed class FakeShell : IShellFileService
    {
        public List<string> Recycled { get; } = [];

        public List<string> Revealed { get; } = [];

        public void OpenDocument(string path) => throw new NotSupportedException();

        public void Reveal(string path) => Revealed.Add(path);

        public RecycleResult MoveToRecycleBin(string path)
        {
            Recycled.Add(path);
            return new(RecycleOutcome.Recycled, "ok");
        }
    }

    private static readonly DateTime Old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<(DuplicatesViewModel Vm, FakeShell Shell)> LoadedAsync(ProtectedPaths? rules = null)
    {
        var shell = new FakeShell();
        IReadOnlyList<DuplicateGroup> groups =
        [
            new(100, "H1", [new(@"D:\a\photo.jpg", Old), new(@"D:\b\photo.jpg", Old.AddDays(1)), new(@"D:\c\photo.jpg", Old.AddDays(2))]),
            new(50, "H2", [new(@"D:\x.zip", Old), new(@"D:\y.zip", Old.AddDays(1))]),
        ];
        var vm = new DuplicatesViewModel((_, _, _, _) => Task.FromResult(groups), shell, rules ?? new ProtectedPaths([], []), @"D:\")
        {
            ConfirmAsync = (_, _) => Task.FromResult(true),
        };
        await vm.SearchCommand.ExecuteAsync(null);
        return (vm, shell);
    }

    [Fact]
    public async Task Keep_oldest_marks_the_other_copies_and_recycles_them()
    {
        var (vm, shell) = await LoadedAsync();

        vm.KeepOldestCommand.Execute(null);
        await vm.RecycleMarkedCommand.ExecuteAsync(null);

        Assert.Equal([@"D:\b\photo.jpg", @"D:\c\photo.jpg", @"D:\y.zip"], shell.Recycled);
        Assert.Empty(vm.Groups); // a single copy left: no longer a duplicate
    }

    [Fact]
    public async Task A_group_with_every_copy_ticked_blocks_everything()
    {
        var (vm, shell) = await LoadedAsync();
        foreach (var f in vm.Groups[1].Files)
        {
            f.IsMarked = true;
        }

        vm.Groups[0].Files[1].IsMarked = true;
        await vm.RecycleMarkedCommand.ExecuteAsync(null);

        Assert.Empty(shell.Recycled);
        Assert.Contains("at least one copy", vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Protected_copies_cannot_be_ticked()
    {
        var (vm, _) = await LoadedAsync(new ProtectedPaths([@"D:\a"], []));
        var file = vm.Groups[0].Files[0];

        file.IsMarked = true;

        Assert.False(file.IsMarked);
        Assert.NotNull(file.Protection);
    }

    [Fact]
    public async Task Refused_confirmation_recycles_nothing()
    {
        var (vm, shell) = await LoadedAsync();
        vm.ConfirmAsync = (_, _) => Task.FromResult(false);
        vm.KeepNewestCommand.Execute(null);

        await vm.RecycleMarkedCommand.ExecuteAsync(null);

        Assert.Empty(shell.Recycled);
        Assert.False(vm.Groups[0].Files[2].IsMarked);
    }

    [Fact]
    public async Task A_copy_can_be_shown_in_explorer_before_deciding()
    {
        var (vm, shell) = await LoadedAsync();

        vm.RevealCommand.Execute(vm.Groups[0].Files[1]);

        Assert.Equal([@"D:\b\photo.jpg"], shell.Revealed);
        Assert.Empty(shell.Recycled);
    }
}
