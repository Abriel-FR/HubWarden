using HubWarden.Core.Files;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk;
using HubWarden.Modules.Disk.Tidy;
using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public class TidyViewModelTests
{
    private sealed class FakeShell : IShellFileService
    {
        public void Reveal(string path)
        {
        }

        public RecycleResult MoveToRecycleBin(string path) => throw new NotSupportedException();
    }

    private sealed class Later : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(60);
    }

    private static AppSettingsStore Settings(TempTree t) => new(Path.Join(t.Root, "settings.json"));

    private static TidyViewModel Create(TempTree t, AppSettingsStore? settings = null)
    {
        Directory.CreateDirectory(Path.Join(t.Root, "Desktop"));
        Directory.CreateDirectory(Path.Join(t.Root, "Downloads"));
        var folders = new TidyFolders(
            [Path.Join(t.Root, "Downloads"), Path.Join(t.Root, "Desktop")],
            Path.Join(t.Root, "Documents"), Path.Join(t.Root, "Pictures"), Path.Join(t.Root, "Videos"), Path.Join(t.Root, "Music"), []);
        return new TidyViewModel(folders, new ProtectedPaths([Path.Join(t.Root, "AppData")], []), new FakeShell(), settings ?? Settings(t), new Later());
    }

    private static void Invoices(TempTree t)
    {
        t.File("Downloads/facture EDF 2026-01.pdf", 10);
        t.File("Downloads/facture EDF 2026-02.pdf", 10);
        t.File("Desktop/facture EDF 2025-02.pdf", 10);
    }

    [Fact]
    public async Task Shows_one_row_per_kind_and_the_files_left_alone()
    {
        using var t = new TempTree();
        Invoices(t);
        t.File("Downloads/old-setup.exe", 10);
        t.File("Downloads/notes.txt", 10);
        var vm = Create(t);

        await vm.ShowAsync();

        Assert.Equal([TidyKind.Invoice, TidyKind.Installer, null], vm.Rows.Select(r => r.Kind));
        Assert.Same(vm.Rows[0], vm.SelectedRow);
        Assert.Equal([true, false, false], vm.Rows.Select(r => r.State));
        var sep = Path.DirectorySeparatorChar;
        Assert.Equal($"→ Documents{sep}Invoices{sep}EDF · 2 folders", vm.Rows[0].Destination);
        Assert.Equal(3, vm.SelectedMoves.Count);
        Assert.False(vm.Rows[2].CanSelect);
        Assert.Equal(5, vm.Rows.Sum(r => r.Files.Count));
    }

    [Fact]
    public async Task Ticks_are_kept_when_the_plan_is_computed_again()
    {
        using var t = new TempTree();
        Invoices(t);
        var vm = Create(t);
        await vm.ShowAsync();

        vm.Rows[0].Files[0].IsSelected = false;
        Assert.Null(vm.Rows[0].State);
        await vm.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.SelectedMoves.Count);

        vm.Rows[0].Toggle();
        Assert.True(vm.Rows[0].State);
        vm.Rows[0].Toggle();
        await vm.AnalyzeCommand.ExecuteAsync(null);
        Assert.Empty(vm.SelectedMoves);
    }

    [Fact]
    public async Task A_chosen_folder_is_remembered_and_can_be_undone()
    {
        using var t = new TempTree();
        Invoices(t);
        var mine = Path.Join(t.Root, "Paperwork");
        var vm = Create(t);
        await vm.ShowAsync();
        vm.PickFolderAsync = () => Task.FromResult<string?>(mine);

        await vm.ChooseDestinationCommand.ExecuteAsync(null);
        Assert.All(vm.SelectedMoves, m => Assert.StartsWith(Path.Join(mine, "EDF"), m.Folder, StringComparison.Ordinal));

        var next = Create(t);
        await next.ShowAsync();
        Assert.True(next.Rows[0].IsCustomDestination);
        await next.ResetDestinationCommand.ExecuteAsync(null);
        Assert.All(next.SelectedMoves, m => Assert.StartsWith(Path.Join(t.Root, "Documents"), m.Folder, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_folder_of_programs_is_refused()
    {
        using var t = new TempTree();
        Invoices(t);
        var settings = Settings(t);
        var vm = Create(t, settings);
        await vm.ShowAsync();
        vm.PickFolderAsync = () => Task.FromResult<string?>(Path.Join(t.Root, "AppData", "Roaming"));

        await vm.ChooseDestinationCommand.ExecuteAsync(null);

        Assert.Null(settings.Current.TidyDestinations);
    }

    [Fact]
    public async Task A_folder_can_be_left_out()
    {
        using var t = new TempTree();
        Invoices(t);
        var vm = Create(t);
        await vm.ShowAsync();

        vm.Sources[1].IsOn = false;
        await (vm.AnalyzeCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal(2, vm.SelectedMoves.Count); // The Desktop holds the third one.
    }
}
