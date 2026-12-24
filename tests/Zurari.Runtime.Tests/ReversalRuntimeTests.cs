using System.Collections.Concurrent;
using System.Collections.Immutable;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.Runtime.Tests;

/// <summary>7e: the check before an undo, and the job engine running one on real files.</summary>
public sealed class ReversalRuntimeTests : IDisposable
{
    private readonly string root = TempDirectory.Create("zurari-undo");

    public void Dispose() => TempDirectory.Delete(root);

    private string At(string relative) => Path.Combine(root, relative);

    private string Make(string relative, string text = "x")
    {
        var path = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static ReversalPlan Plan(OperationKind kind, bool isUndo, params Reversal[] actions)
    {
        var items = ImmutableArray.CreateBuilder<ReversalItem>();
        for (var i = 0; i < actions.Length; i++)
        {
            var (from, to) = actions[i] switch
            {
                Reversal.MoveBack m => (m.From, m.To),
                Reversal.CopyAgain c => (c.From, c.To),
                Reversal.Recycle r => (r.Path, null),
                Reversal.MakeFolder f => (null, f.Path),
                _ => ((string?)null, (string?)null),
            };
            items.Add(new ReversalItem(i, actions[i], new OperationRecord(from, to, OperationOutcome.Ok)));
        }

        return new ReversalPlan(1, 1, kind, isUndo, DateTime.Now, items.ToImmutable());
    }

    private static string? Problem(ReversalPlan plan)
    {
        var blocked = ReversalPreflight.Check(plan);
        return blocked.IsEmpty ? null : Assert.Single(blocked).Reason;
    }

    /// <summary>Runs a plan to its end; <paramref name="cancelFirst"/> cancels it at its first progress.</summary>
    private static (Msg.OperationFinished? Report, Msg End) Run(ReversalPlan plan, bool cancelFirst = false)
    {
        var queue = new BlockingCollection<Msg>();
        JobEngine? engine = null;
        using var ready = new ManualResetEventSlim();
        engine = new JobEngine(msg =>
        {
            if (cancelFirst && msg is Msg.JobProgress)
            {
                ready.Wait();
                engine!.Submit(new Effect.CancelJob(plan.JobId));
            }

            queue.Add(msg);
        });
        ready.Set();
        using (engine)
        {
            engine.Submit(new Effect.RunReversals(plan));
            Msg.OperationFinished? report = null;
            while (queue.TryTake(out var msg, TimeSpan.FromSeconds(10)))
            {
                switch (msg)
                {
                    case Msg.OperationFinished finished:
                        report = finished;
                        break;
                    case Msg.JobCompleted or Msg.JobCancelled:
                        return (report, msg);
                }
            }
        }

        throw new TimeoutException("The undo did not end.");
    }

    // ---- The check -----------------------------------------------------------------------------

    [Fact]
    public void Moving_back_needs_the_item_a_free_place_and_its_folder()
    {
        var here = Make(@"b\x.txt");
        Directory.CreateDirectory(At("a"));

        Assert.Null(Problem(Plan(OperationKind.Move, true, new Reversal.MoveBack(here, At(@"a\x.txt")))));
        Assert.Contains("なくなって", Problem(Plan(OperationKind.Move, true, new Reversal.MoveBack(At(@"b\gone"), At(@"a\gone")))));
        Assert.Contains("フォルダーが", Problem(Plan(OperationKind.Move, true, new Reversal.MoveBack(here, At(@"nowhere\x.txt")))));

        Make(@"a\x.txt");
        Assert.Contains("元の場所に同名", Problem(Plan(OperationKind.Move, true, new Reversal.MoveBack(here, At(@"a\x.txt")))));
        Assert.Contains("行き先に同名", Problem(Plan(OperationKind.Copy, false, new Reversal.CopyAgain(here, At(@"a\x.txt")))));
    }

    [Fact]
    public void A_copy_changed_since_is_not_recycled()
    {
        var file = Make(@"b\x.txt");
        var inside = Make(@"b\dir\one.txt");
        var plan = Plan(OperationKind.Copy, true, new Reversal.Recycle(file), new Reversal.Recycle(At(@"b\dir")));
        Assert.Empty(ReversalPreflight.Check(plan));

        // Something undone inside moves the folder's own time; that alone is not a change.
        Directory.SetLastWriteTime(At(@"b\dir"), DateTime.Now.AddMinutes(5));
        Assert.Empty(ReversalPreflight.Check(plan));

        File.SetLastWriteTime(file, DateTime.Now.AddMinutes(5));
        File.SetLastWriteTime(inside, DateTime.Now.AddMinutes(5));
        var blocked = ReversalPreflight.Check(plan);
        Assert.Equal(2, blocked.Length);
        Assert.Contains("変更", blocked[0].Reason);
        Assert.Contains("one.txt", blocked[1].Reason);
    }

    [Fact]
    public void A_new_folder_is_recycled_only_while_empty()
    {
        Directory.CreateDirectory(At("new"));
        var plan = Plan(OperationKind.NewFolder, true, new Reversal.Recycle(At("new")));
        Assert.Null(Problem(plan));

        Make(@"new\x.txt");
        Assert.Contains("中に項目", Problem(plan));
    }

    // ---- Running -------------------------------------------------------------------------------

    [Fact]
    public void Files_folders_and_a_change_of_case_go_back()
    {
        Make(@"b\x.txt", "file");
        Make(@"b\dir\in.txt", "inside");
        Make(@"b\Case.txt");
        Directory.CreateDirectory(At("a"));

        var (report, end) = Run(Plan(
            OperationKind.Move,
            true,
            new Reversal.MoveBack(At(@"b\x.txt"), At(@"a\x.txt")),
            new Reversal.MoveBack(At(@"b\dir"), At(@"a\dir")),
            new Reversal.MoveBack(At(@"b\Case.txt"), At(@"b\case.txt"))));

        Assert.All(report!.Records, r => Assert.Equal(OperationOutcome.Ok, r.Outcome));
        Assert.Equal("file", File.ReadAllText(At(@"a\x.txt")));
        Assert.Equal("inside", File.ReadAllText(At(@"a\dir\in.txt")));
        Assert.Equal("case.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(At("b")))));
        var affected = Assert.IsType<Msg.JobCompleted>(end).AffectedDirs;
        Assert.Contains(At("a"), affected);
        Assert.Contains(At("b"), affected);
    }

    [Fact]
    public void A_row_that_cannot_be_done_fails_alone_and_nothing_is_overwritten()
    {
        Make(@"b\1", "mine");
        Make(@"b\2");
        Make(@"a\1", "theirs");

        var (report, _) = Run(Plan(
            OperationKind.Move,
            true,
            new Reversal.MoveBack(At(@"b\1"), At(@"a\1")),
            new Reversal.MoveBack(At(@"b\2"), At(@"a\2"))));

        Assert.Equal(OperationOutcome.Failed, report!.Records[0].Outcome);
        Assert.Contains("同名", report.Records[0].Reason);
        Assert.Equal(OperationOutcome.Ok, report.Records[1].Outcome);
        Assert.Equal("theirs", File.ReadAllText(At(@"a\1")));
        Assert.Equal("mine", File.ReadAllText(At(@"b\1")));
    }

    [Fact]
    public void Copying_again_brings_empty_folders_and_times_and_making_a_folder_makes_it()
    {
        var file = Make(@"a\dir\in.txt", "inside");
        Directory.CreateDirectory(At(@"a\dir\empty"));
        var written = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, written);
        Directory.CreateDirectory(At("b"));

        Run(Plan(OperationKind.Copy, false, new Reversal.CopyAgain(At(@"a\dir"), At(@"b\dir"))));
        Run(Plan(OperationKind.NewFolder, false, new Reversal.MakeFolder(At(@"b\new"))));

        Assert.Equal("inside", File.ReadAllText(At(@"b\dir\in.txt")));
        Assert.Equal(written, File.GetLastWriteTimeUtc(At(@"b\dir\in.txt")));
        Assert.True(Directory.Exists(At(@"b\dir\empty")));
        Assert.True(Directory.Exists(At(@"b\new")));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Between_drives_it_copies_back_and_then_deletes()
    {
        // \\?\C:\ has another root than C:\, so the engine takes the way it takes between drives.
        var readOnly = Make(@"b\dir\in.txt", "inside");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        Directory.CreateDirectory(At(@"b\dir\empty"));
        Directory.CreateDirectory(At("a"));

        var (report, _) = Run(Plan(
            OperationKind.Move, true, new Reversal.MoveBack(At(@"b\dir"), @"\\?\" + At(@"a\dir"))));

        Assert.Equal(OperationOutcome.Ok, Assert.Single(report!.Records).Outcome);
        Assert.False(Directory.Exists(At(@"b\dir")));
        Assert.Equal("inside", File.ReadAllText(At(@"a\dir\in.txt")));
        Assert.True(Directory.Exists(At(@"a\dir\empty")));
        File.SetAttributes(At(@"a\dir\in.txt"), FileAttributes.Normal);
    }

    [Fact]
    public void A_file_in_use_between_drives_leaves_both_sides_as_they_were()
    {
        Make(@"b\dir\1.txt");
        var held = Make(@"b\dir\2.txt");
        Directory.CreateDirectory(At("a"));
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var (report, _) = Run(Plan(
                OperationKind.Move, true, new Reversal.MoveBack(At(@"b\dir"), @"\\?\" + At(@"a\dir"))));
            Assert.Equal(OperationOutcome.Failed, Assert.Single(report!.Records).Outcome);
        }

        Assert.False(Directory.Exists(At(@"a\dir")));
        Assert.True(File.Exists(At(@"b\dir\1.txt")));
        Assert.True(File.Exists(held));
    }

    /// <summary>
    /// The first file is finished, read-only attribute and all, before the second one fails. Only
    /// Windows refuses to delete a read-only file, so elsewhere this passes without the clearing.
    /// </summary>
    [Fact]
    public void A_copy_that_fails_part_way_takes_away_the_read_only_files_it_made()
    {
        var readOnly = Make(@"a\dir\1.txt");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var held = Make(@"a\dir\2.txt");
        Directory.CreateDirectory(At("b"));
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var (report, _) = Run(Plan(OperationKind.Copy, false, new Reversal.CopyAgain(At(@"a\dir"), At(@"b\dir"))));
            Assert.Equal(OperationOutcome.Failed, Assert.Single(report!.Records).Outcome);
        }

        File.SetAttributes(readOnly, FileAttributes.Normal);
        Assert.False(Directory.Exists(At(@"b\dir")));
    }

    [Fact]
    public void Cancelled_before_the_first_row_nothing_moves_and_there_is_no_report()
    {
        Make(@"b\1");
        Directory.CreateDirectory(At("a"));

        var (report, end) = Run(
            Plan(OperationKind.Move, true, new Reversal.MoveBack(At(@"b\1"), At(@"a\1"))), cancelFirst: true);

        Assert.IsType<Msg.JobCancelled>(end);
        Assert.Null(report);
        Assert.True(File.Exists(At(@"b\1")));
    }

    // ---- 7d's rows -----------------------------------------------------------------------------

    [Fact]
    public void A_folder_copied_into_one_already_there_is_reported_as_merged()
    {
        Make(@"src\dir\new.txt");
        Make(@"src\fresh\x.txt");
        Make(@"dest\dir\theirs.txt");
        var queue = new BlockingCollection<Msg>();
        using var engine = new JobEngine(queue.Add);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [At(@"src\dir"), At(@"src\fresh")], At("dest")));

        while (queue.TryTake(out var msg, TimeSpan.FromSeconds(10)))
        {
            if (msg is Msg.OperationFinished report)
            {
                Assert.True(report.Records[0].Merged);
                Assert.IsType<UndoAvailability.Unavailable>(report.Records[0].UndoFor(report.Kind));
                Assert.False(report.Records[1].Merged);
                return;
            }
        }

        Assert.Fail("No report.");
    }

    [Fact]
    public void The_log_file_names_undos_and_redos()
    {
        var record = new OperationRecord(@"C:\b\x", @"C:\a\x", OperationOutcome.Ok);
        var undo = new OperationReport(2, OperationKind.Move, DateTime.Now, [record]) { ReversalOf = 1, IsUndo = true };

        Assert.Contains("\tUNDO MOVE\t", OperationLogFile.FormatLine(undo, record));
        Assert.Contains("\tREDO MOVE\t", OperationLogFile.FormatLine(undo with { IsUndo = false }, record));
    }
}
