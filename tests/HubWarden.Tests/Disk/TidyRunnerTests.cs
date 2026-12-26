using HubWarden.Core.Files;
using HubWarden.Modules.Disk.Tidy;

namespace HubWarden.Tests.Disk;

/// <summary>Same promises as the Windows service: never replaces, never copies.</summary>
internal sealed class PlainMover : IFileMoveService
{
    public Dictionary<string, FileMoveOutcome> Answers { get; } = [];

    public Action<string, string>? Before { get; set; }

    public FileMoveOutcome Move(string path, string newPath)
    {
        Before?.Invoke(path, newPath);
        if (Answers.TryGetValue(Path.GetFileName(path), out var answer))
        {
            return answer;
        }

        if (File.Exists(newPath))
        {
            return FileMoveOutcome.NameTaken;
        }

        File.Move(path, newPath);
        return FileMoveOutcome.Moved;
    }
}

public class TidyRunnerTests
{
    private sealed class FakeBin : IRecycleBinService
    {
        public RecycleOutcome Move(string path)
        {
            File.Delete(path);
            return RecycleOutcome.Recycled;
        }

        public RecycleBinContent? Read() => null;

        public bool Empty() => throw new NotSupportedException();

        public void Open() => throw new NotSupportedException();
    }

    private static TidyJournal Journal(TempTree t) => new(Path.Join(t.Root, "journal"));

    private static TidyMove Move(TempTree t, string file, string? folder)
    {
        var path = t.File(file, 10);
        var info = new FileInfo(path);
        var changed = info.LastWriteTimeUtc > info.CreationTimeUtc ? info.LastWriteTimeUtc : info.CreationTimeUtc;
        return new TidyMove(path, 10, changed, TidyKind.Invoice, folder is null ? null : Path.Join(t.Root, folder), false, null, null, TidyCloud.None);
    }

    private static Task<TidyOutcome> Run(TempTree t, PlainMover mover, params TidyMove[] moves) =>
        TidyRunner.RunAsync(moves, Journal(t), mover, new FakeBin(), DateTime.UtcNow, null, TestContext.Current.CancellationToken);

    private static Task<TidyOutcome> Undo(TempTree t, PlainMover? mover = null) =>
        TidyRunner.UndoAsync(Journal(t).Read()[0], mover ?? new PlainMover(), null, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Moves_then_puts_back_and_removes_the_folders_it_created()
    {
        using var t = new TempTree();
        t.File("Documents/mine.txt", 1);
        var a = Move(t, "Downloads/a.pdf", "Documents/Invoices/2026");
        var b = Move(t, "Downloads/b.pdf", "Documents/Invoices/2025");

        var outcome = await Run(t, new PlainMover(), a, b);

        Assert.Equal((2, 0, 0), (outcome.Moved, outcome.Skipped, outcome.NotTried));
        Assert.True(File.Exists(Path.Join(t.Root, "Documents", "Invoices", "2026", "a.pdf")));
        Assert.Equal(2, TidyRunner.CountUndoable(Journal(t).Read()[0]));

        Assert.Equal(2, (await Undo(t)).Moved);
        Assert.True(File.Exists(a.Path));
        Assert.True(File.Exists(b.Path));
        Assert.False(Directory.Exists(Path.Join(t.Root, "Documents", "Invoices")));
        Assert.True(File.Exists(Path.Join(t.Root, "Documents", "mine.txt")));
        Assert.True(Journal(t).Read()[0].IsUndone);
        Assert.Equal(0, (await Undo(t)).Moved);
    }

    [Fact]
    public async Task Each_move_is_written_before_it_is_done()
    {
        using var t = new TempTree();
        var written = false;
        var mover = new PlainMover { Before = (from, to) => written = Journal(t).Read()[0].Moves.Any(m => m.From == from && m.To == to) };

        await Run(t, mover, Move(t, "Downloads/a.pdf", "Documents"));

        Assert.True(written);
    }

    [Fact]
    public async Task Never_replaces_a_file()
    {
        using var t = new TempTree();
        var existing = t.File("Documents/a.pdf", 99);
        var move = Move(t, "Downloads/a.pdf", "Documents");

        await Run(t, new PlainMover(), move);

        Assert.Equal(99, new FileInfo(existing).Length);
        Assert.True(File.Exists(Path.Join(t.Root, "Documents", "a (2).pdf")));

        // The old place is taken: the undo leaves both files alone.
        t.File("Downloads/a.pdf", 5);
        var undo = await Undo(t);
        Assert.Equal((0, 1), (undo.Moved, undo.Skipped));
        Assert.Equal(5, new FileInfo(move.Path).Length);
        Assert.True(File.Exists(Path.Join(t.Root, "Documents", "a (2).pdf")));
    }

    [Fact]
    public async Task A_file_changed_since_the_plan_or_since_the_move_stays()
    {
        using var t = new TempTree();
        var changed = Move(t, "Downloads/a.pdf", "Documents");
        t.File("Downloads/a.pdf", 11);
        var kept = Move(t, "Downloads/b.pdf", "Documents");

        var outcome = await Run(t, new PlainMover(), changed, kept);
        Assert.Equal((1, 1), (outcome.Moved, outcome.Skipped));

        t.File("Documents/b.pdf", 12);
        Assert.Equal(1, (await Undo(t)).Skipped);
        Assert.Equal(12, new FileInfo(Path.Join(t.Root, "Documents", "b.pdf")).Length);
    }

    [Fact]
    public async Task The_first_refusal_stops_everything()
    {
        using var t = new TempTree();
        var mover = new PlainMover { Answers = { ["b.pdf"] = FileMoveOutcome.AccessDenied } };
        var last = Move(t, "Downloads/c.pdf", "Documents");

        var outcome = await Run(t, mover, Move(t, "Downloads/a.pdf", "Documents"), Move(t, "Downloads/b.pdf", "Documents"), last);

        Assert.Equal((1, 0, 2), (outcome.Moved, outcome.Skipped, outcome.NotTried));
        Assert.Equal(Path.Join(t.Root, "Documents"), outcome.DeniedFolder);
        Assert.True(File.Exists(last.Path));
        Assert.Equal(1, (await Undo(t)).Moved);
    }

    [Fact]
    public async Task A_file_in_use_is_skipped_and_the_bin_is_not_undone()
    {
        using var t = new TempTree();
        var mover = new PlainMover { Answers = { ["open.pdf"] = FileMoveOutcome.InUse } };

        var outcome = await Run(t, mover, Move(t, "Downloads/open.pdf", "Documents"), Move(t, "Downloads/setup.exe", null));

        Assert.Equal((0, 1, 1), (outcome.Moved, outcome.Recycled, outcome.Skipped));
        Assert.Null(outcome.Journal);
        Assert.DoesNotContain(Journal(t).Read()[0].Moves, m => m.From!.EndsWith("setup.exe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_damaged_journal_keeps_its_good_lines()
    {
        using var t = new TempTree();
        await Run(t, new PlainMover(), Move(t, "Downloads/a.pdf", "Documents"));
        var file = Journal(t).Read()[0].File;
        await File.AppendAllTextAsync(file, "{\"From\":\"relative.pdf\",\"To\":\"x\"}\n{\"From\":\"C:", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Join(t.Root, "journal", "other.jsonl"), "{}", TestContext.Current.CancellationToken);

        Assert.Single(Assert.Single(Journal(t).Read()).Moves);
    }
}
