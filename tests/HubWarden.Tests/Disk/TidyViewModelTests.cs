using HubWarden.Core.Documents;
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
        public List<string> Opened { get; } = [];

        public void OpenDocument(string path) => Opened.Add(path);

        public void Reveal(string path)
        {
        }

        public RecycleResult MoveToRecycleBin(string path) => throw new NotSupportedException();
    }

    private sealed class NoBin : IRecycleBinService
    {
        public RecycleOutcome Move(string path) => throw new NotSupportedException();

        public RecycleBinContent? Read() => null;

        public bool Empty() => throw new NotSupportedException();

        public void Open() => throw new NotSupportedException();
    }

    /// <summary>Answers from the name of the file.</summary>
    private sealed class FakeReader : IDocumentReader
    {
        public List<string> Asked { get; } = [];

        public bool HasOcr { get; set; } = true;

        public Task<DocumentText> ReadAsync(string path, bool useOcr, CancellationToken cancellationToken)
        {
            Asked.Add(Path.GetFileName(path));
            if (Path.GetFileNameWithoutExtension(path).StartsWith("picture", StringComparison.Ordinal))
            {
                return Task.FromResult(!useOcr ? DocumentText.Without(DocumentStatus.NoText)
                    : !HasOcr ? DocumentText.Without(DocumentStatus.NoOcr)
                    : new DocumentText(DocumentStatus.Read, "Facture TVA TTC") { IsOcr = true });
            }

            return Task.FromResult(Path.GetFileNameWithoutExtension(path) switch
            {
                "document(3)" => new DocumentText(DocumentStatus.Read, "EDF Facture du 12/08/2025 TVA TTC"),
                "locked" => DocumentText.Without(DocumentStatus.Protected),
                "blocked" => DocumentText.Without(DocumentStatus.ReaderBlocked),
                _ => new DocumentText(DocumentStatus.Read, "nothing special"),
            });
        }
    }

    private sealed class Later : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(60);
    }

    private static AppSettingsStore Settings(TempTree t) => new(Path.Join(t.Root, "settings.json"));

    private static TidyViewModel Create(TempTree t, AppSettingsStore? settings = null, IDocumentReader? reader = null, IShellFileService? shell = null)
    {
        Directory.CreateDirectory(Path.Join(t.Root, "Desktop"));
        Directory.CreateDirectory(Path.Join(t.Root, "Downloads"));
        var folders = new TidyFolders(
            [Path.Join(t.Root, "Downloads"), Path.Join(t.Root, "Desktop")],
            Path.Join(t.Root, "Documents"), Path.Join(t.Root, "Pictures"), Path.Join(t.Root, "Videos"), Path.Join(t.Root, "Music"), []);
        return new TidyViewModel(folders, new ProtectedPaths([Path.Join(t.Root, "AppData")], []), new TidyJournal(Path.Join(t.Root, "journal")), new PlainMover(), new NoBin(), shell ?? new FakeShell(), reader ?? new FakeReader(), settings ?? Settings(t), new Later());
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
    public async Task Reads_the_unknown_documents_only_after_a_yes()
    {
        using var t = new TempTree();
        Invoices(t);
        foreach (var name in new[] { "document(3).pdf", "locked.pdf", "story.docx", "unknown.xyz" })
        {
            t.File($"Downloads/{name}", 10);
        }

        var reader = new FakeReader();
        var shell = new FakeShell();
        var vm = Create(t, null, reader, shell);
        await vm.ShowAsync();
        Assert.True(vm.ShowReadOffer);

        vm.ConfirmReadAsync = _ => Task.FromResult(TidyReadAnswer.Cancel);
        await vm.ReadCommand.ExecuteAsync(null);
        Assert.Empty(reader.Asked);

        vm.ConfirmReadAsync = _ => Task.FromResult(TidyReadAnswer.Text);
        await vm.ReadCommand.ExecuteAsync(null);
        Assert.Equal(["document(3).pdf", "locked.pdf", "story.docx"], reader.Asked.Order());
        Assert.False(vm.ShowReadOffer);

        // Apart from the invoices known by their name, and not ticked.
        Assert.Equal([(TidyKind.Invoice, false), (TidyKind.Invoice, true), ((TidyKind?)null, false)], vm.Rows.Select(r => (r.Kind, r.IsRead)));
        Assert.Equal([true, false, false], vm.Rows.Select(r => r.State));
        var file = Assert.Single(vm.Rows[1].Files);
        Assert.Equal("words found: facture, TTC, TVA, EDF, 2025-08-12", file.WordsText);
        Assert.Contains(vm.Rows[2].Files, f => f is { Name: "locked.pdf", Detail: "Protected by a password" });

        vm.SelectedRow = vm.Rows[1];
        vm.SelectedFile = file;
        vm.OpenCommand.Execute(null);
        Assert.Equal([file.Path], shell.Opened);
        vm.SelectedRow.TickAll();
        Assert.Equal(4, vm.SelectedMoves.Count);

        // Not read again as long as the files do not change.
        await vm.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal(4, vm.SelectedMoves.Count);
        Assert.False(vm.ShowReadOffer);
    }

    [Fact]
    public async Task Stops_at_once_when_the_reader_is_blocked()
    {
        using var t = new TempTree();
        t.File("Downloads/blocked.pdf", 10);
        var reader = new FakeReader();
        var vm = Create(t, null, reader);
        await vm.ShowAsync();
        vm.ConfirmReadAsync = _ => Task.FromResult(TidyReadAnswer.Text);

        await vm.ReadCommand.ExecuteAsync(null);

        Assert.Single(reader.Asked);
        Assert.True(vm.ResultIsWarning);
        Assert.True(vm.ShowReadOffer); // The user may allow it, then try again.
    }

    [Fact]
    public async Task Scans_and_pictures_need_the_ocr_box()
    {
        using var t = new TempTree();
        t.File("Downloads/picture.png", 10);
        t.File("Downloads/picture.pdf", 10);
        t.File("Downloads/story.pdf", 10);
        var reader = new FakeReader();
        var vm = Create(t, null, reader);
        await vm.ShowAsync();

        // Without the box, the picture is not even opened, and the scan is found to have no text.
        TidyReadQuestion? question = null;
        vm.ConfirmReadAsync = q => Task.FromResult((question = q, TidyReadAnswer.Text).Item2);
        await vm.ReadCommand.ExecuteAsync(null);
        Assert.NotNull(question!.Ocr);
        Assert.Equal(["picture.pdf", "story.pdf"], reader.Asked.Order());
        Assert.True(vm.ShowReadOffer);

        // Only scans are left: the question is about OCR itself.
        reader.HasOcr = false;
        vm.ConfirmReadAsync = q => Task.FromResult((question = q, TidyReadAnswer.TextAndOcr).Item2);
        await vm.ReadCommand.ExecuteAsync(null);
        Assert.Null(question!.Ocr);
        Assert.True(vm.ResultIsWarning);
        Assert.True(vm.ShowReadOffer); // The user may add it to Windows, then try again.

        reader.HasOcr = true;
        await vm.ReadCommand.ExecuteAsync(null);
        var row = vm.Rows.Single(r => r.IsRead);
        Assert.Equal(2, row.Files.Count);
        Assert.Equal("Read by OCR", row.ReadText);
        Assert.False(row.State);
        Assert.False(vm.ShowReadOffer);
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
    public async Task Moves_only_after_confirmation_then_puts_everything_back()
    {
        using var t = new TempTree();
        Invoices(t);
        var vm = Create(t);
        await vm.ShowAsync();
        await vm.TidyCommand.ExecuteAsync(null); // Nobody to ask: nothing moves.
        TidyQuestion? asked = null;
        vm.ConfirmAsync = q =>
        {
            asked = q;
            return Task.FromResult(false);
        };
        await vm.TidyCommand.ExecuteAsync(null);
        Assert.Contains("2 folders will be created.", asked!.Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Join(t.Root, "Documents")));
        Assert.False(vm.HasResult);

        vm.ConfirmAsync = _ => Task.FromResult(true);
        await vm.TidyCommand.ExecuteAsync(null);
        Assert.Equal("3 files tidied up.", vm.ResultMessage);
        Assert.True(File.Exists(Path.Join(t.Root, "Documents", "Invoices", "EDF", "2025", "facture EDF 2025-02.pdf")));
        Assert.Empty(vm.Rows);

        await vm.UndoCommand.ExecuteAsync(null);
        Assert.Equal("3 files put back.", vm.ResultMessage);
        Assert.False(vm.CanUndo);
        Assert.True(File.Exists(Path.Join(t.Root, "Desktop", "facture EDF 2025-02.pdf")));
    }

    [Fact]
    public async Task An_earlier_tidy_up_can_be_undone_from_the_history()
    {
        using var t = new TempTree();
        Invoices(t);
        var before = Create(t);
        before.ConfirmAsync = _ => Task.FromResult(true);
        await before.ShowAsync();
        await before.TidyCommand.ExecuteAsync(null);

        var vm = Create(t); // The app was closed and opened again.
        vm.ConfirmAsync = _ => Task.FromResult(true);
        await vm.LoadHistoryAsync();
        var run = Assert.Single(vm.History);
        Assert.Equal("3 files · can be undone", run.Detail);

        await vm.UndoRunCommand.ExecuteAsync(run);
        Assert.Equal("3 files put back.", vm.ResultMessage);
        await vm.LoadHistoryAsync();
        Assert.False(vm.History[0].CanUndo);
        Assert.Equal("3 files · undone", vm.History[0].Detail);
    }

    [Fact]
    public async Task Added_folders_and_suppliers_are_remembered()
    {
        using var t = new TempTree();
        for (var i = 1; i <= 3; i++)
        {
            t.File($"Scans/facture Dupont {i}.pdf", 10);
        }

        var vm = Create(t);
        vm.PickFolderAsync = () => Task.FromResult<string?>(Path.Join(t.Root, "Scans"));
        await vm.AddSourceCommand.ExecuteAsync(null);
        await vm.AnalyzeCommand.ExecutionTask!;
        vm.Suppliers = "Dupont = Plumber";
        await vm.AnalyzeCommand.ExecutionTask!;
        vm.Sources[0].IsOn = false;
        await vm.AnalyzeCommand.ExecutionTask!;

        var next = Create(t);
        await next.ShowAsync();
        Assert.Equal([false, true, true], next.Sources.Select(s => s.IsOn));
        Assert.Equal(3, next.SelectedMoves.Count);
        Assert.All(next.SelectedMoves, m => Assert.Equal("Plumber", m.Party));
    }

    [Fact]
    public async Task Rules_are_written_checked_and_remembered()
    {
        using var t = new TempTree();
        t.File("Downloads/plan terrasse.pdf", 10);
        t.File("Downloads/export.csv", 10);
        var settings = Settings(t);
        var vm = Create(t, settings);
        var picked = Path.Join(t.Root, "AppData");
        vm.PickFolderAsync = () => Task.FromResult<string?>(picked);
        await vm.ShowAsync();

        var edited = vm.EditRules();
        var rule = Assert.Single(edited.Rules); // Ready to be filled in.
        rule.Words = " terrasse,, jardin ";
        Assert.False(vm.TrySaveRules(edited));
        Assert.Equal("Choose a folder for: terrasse, jardin.", edited.Message);
        await rule.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Null(rule.Folder); // Protected.
        Assert.True(edited.HasMessage);

        picked = Path.Join(t.Root, "Documents", "Garden");
        await rule.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Equal(Path.Join("Documents", "Garden"), rule.FolderText);
        edited.AddCommand.Execute(null);
        edited.Rules[1].Words = ".csv";
        picked = Path.Join(t.Root, "Tables");
        await edited.Rules[1].ChooseFolderCommand.ExecuteAsync(null);
        edited.AddCommand.Execute(null); // Left empty: ignored.
        Assert.True(vm.TrySaveRules(edited));
        await vm.AnalyzeCommand.ExecutionTask!;

        Assert.Equal(TidyKind.Custom, vm.Rows[0].Kind);
        Assert.Equal("→ 2 folders", vm.Rows[0].Destination);
        Assert.False(vm.Rows[0].HasDestination);
        Assert.Equal(2, vm.SelectedMoves.Count);

        var again = Create(t, Settings(t)).EditRules();
        Assert.Equal(["terrasse, jardin", ".csv"], again.Rules.Select(r => r.Words));
        again.Rules[0].RemoveCommand.Execute(null);
        Assert.Equal(".csv", Assert.Single(again.Read()!).Words);
    }

    [Fact]
    public async Task Rules_also_look_in_the_text_and_a_change_offers_to_read_again()
    {
        using var t = new TempTree();
        t.File("Downloads/story.docx", 10);
        t.File("Downloads/document(3).pdf", 10);
        var vm = Create(t);
        vm.PickFolderAsync = () => Task.FromResult<string?>(Path.Join(t.Root, "Special"));
        vm.ConfirmReadAsync = _ => Task.FromResult(TidyReadAnswer.Text);
        await vm.ShowAsync();
        await vm.ReadCommand.ExecuteAsync(null);
        Assert.False(vm.CanRead);

        var edited = vm.EditRules();
        edited.Rules[0].Words = "special";
        await edited.Rules[0].ChooseFolderCommand.ExecuteAsync(null);
        Assert.True(vm.TrySaveRules(edited));
        await vm.AnalyzeCommand.ExecutionTask!;
        Assert.True(vm.CanRead);
        Assert.Contains(vm.Rows, r => r is { Kind: TidyKind.Invoice, IsRead: true }); // Still known.
        await vm.ReadCommand.ExecuteAsync(null);

        var file = Assert.Single(vm.Rows.Single(r => r.Kind == TidyKind.Custom).Files);
        Assert.Equal("story.docx", file.Name);
        Assert.False(file.IsSelected); // To check.
        Assert.Equal(Path.Join(t.Root, "Special"), file.Move!.Folder);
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
