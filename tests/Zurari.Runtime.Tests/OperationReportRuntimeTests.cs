using System.Collections.Concurrent;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.Runtime.Tests;

/// <summary>7d: the rows the job engine, rename and new folder report, and the log file.</summary>
public sealed class OperationReportRuntimeTests : IDisposable
{
    private readonly string root = TempDirectory.Create("zurari-oplog");

    public void Dispose() => TempDirectory.Delete(root);

    private static T WaitFor<T>(ConcurrentQueue<Msg> queue, List<Msg> seen)
        where T : Msg
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (queue.TryDequeue(out var msg))
            {
                seen.Add(msg);
                if (msg is T found)
                {
                    return found;
                }

                continue;
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException($"No {typeof(T).Name} was posted.");
    }

    private string Make(string relative, string text = "x")
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static Msg.OperationFinished ReportBefore<TDone>(List<Msg> seen)
        where TDone : Msg
    {
        var report = -1;
        var done = -1;
        for (var i = 0; i < seen.Count; i++)
        {
            if (seen[i] is Msg.OperationFinished)
            {
                report = i;
            }

            if (seen[i] is TDone)
            {
                done = i;
            }
        }

        Assert.True(report >= 0 && report < done, "The report comes before the operation's own completion.");
        return (Msg.OperationFinished)seen[report];
    }

    [Fact]
    public void A_copy_reports_one_row_per_top_level_item()
    {
        var file = Make(@"src\a.txt");
        Make(@"src\dir\one.txt");
        Make(@"src\dir\two.txt");
        var dest = Path.Combine(root, "dest");
        Directory.CreateDirectory(dest);

        var queue = new ConcurrentQueue<Msg>();
        var seen = new List<Msg>();
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [file, Path.Combine(root, "src", "dir")], dest));
        WaitFor<Msg.JobCompleted>(queue, seen);

        var report = ReportBefore<Msg.JobCompleted>(seen);
        Assert.Equal(OperationKind.Copy, report.Kind);
        Assert.Equal(
            [
                new OperationRecord(file, Path.Combine(dest, "a.txt"), OperationOutcome.Ok),
                new OperationRecord(Path.Combine(root, "src", "dir"), Path.Combine(dest, "dir"), OperationOutcome.Ok),
            ],
            report.Records);
    }

    [Fact]
    public void Skipped_and_overwritten_files_are_on_the_row()
    {
        var a = Make(@"src\a.txt", "new");
        Make(@"src\dir\one.txt");
        Make(@"src\dir\two.txt");
        Make(@"dest\a.txt", "old");
        Make(@"dest\dir\one.txt", "old");
        var dest = Path.Combine(root, "dest");

        var skipQueue = new ConcurrentQueue<Msg>();
        var skipSeen = new List<Msg>();
        using (var engine = new JobEngine(skipQueue.Enqueue))
        {
            engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [a, Path.Combine(root, "src", "dir")], dest));
            WaitFor<Msg.JobConflictAsked>(skipQueue, skipSeen);
            engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Skip, ToRest: true));
            WaitFor<Msg.JobCompleted>(skipQueue, skipSeen);
        }

        var skipped = ReportBefore<Msg.JobCompleted>(skipSeen).Records;
        Assert.Equal(OperationOutcome.Skipped, skipped[0].Outcome);
        Assert.Equal(OperationOutcome.Ok, skipped[1].Outcome);
        Assert.Equal(1, skipped[1].SkippedInside);
        Assert.IsType<UndoAvailability.Unavailable>(skipped[1].UndoFor(OperationKind.Copy));

        var overwriteQueue = new ConcurrentQueue<Msg>();
        var overwriteSeen = new List<Msg>();
        using (var engine = new JobEngine(overwriteQueue.Enqueue))
        {
            engine.Submit(new Effect.RunFileJob(2, JobKind.Copy, [a], dest));
            WaitFor<Msg.JobConflictAsked>(overwriteQueue, overwriteSeen);
            engine.Submit(new Effect.ResolveJobConflict(2, ConflictDecision.Overwrite));
            WaitFor<Msg.JobCompleted>(overwriteQueue, overwriteSeen);
        }

        var overwritten = Assert.Single(ReportBefore<Msg.JobCompleted>(overwriteSeen).Records);
        Assert.True(overwritten.Overwrote);
        Assert.Equal(OperationOutcome.Ok, overwritten.Outcome);
    }

    [Fact]
    public void A_same_volume_move_reports_a_row_that_moves_back()
    {
        var a = Make(@"src\a.txt");
        var dest = Path.Combine(root, "dest");
        Directory.CreateDirectory(dest);

        var queue = new ConcurrentQueue<Msg>();
        var seen = new List<Msg>();
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Move, [a], dest));
        WaitFor<Msg.JobCompleted>(queue, seen);

        var report = ReportBefore<Msg.JobCompleted>(seen);
        Assert.Equal(OperationKind.Move, report.Kind);
        var row = Assert.Single(report.Records);
        Assert.Equal(
            new UndoAvailability.Available(new Reversal.MoveBack(Path.Combine(dest, "a.txt"), a)),
            row.UndoFor(OperationKind.Move));
    }

    [Fact]
    public void A_job_cancelled_at_the_conflict_prompt_reports_nothing()
    {
        var a = Make(@"src\a.txt");
        Make(@"dest\a.txt");

        var queue = new ConcurrentQueue<Msg>();
        var seen = new List<Msg>();
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [a], Path.Combine(root, "dest")));
        WaitFor<Msg.JobConflictAsked>(queue, seen);
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Cancel));
        WaitFor<Msg.JobCancelled>(queue, seen);

        Assert.DoesNotContain(seen, m => m is Msg.OperationFinished);
    }

    [Fact]
    public void Rename_and_new_folder_report_one_row_each()
    {
        Make(@"here\old.txt");
        var here = new Location.RealDirectory(Path.Combine(root, "here"));
        var at = new ColumnRef(new PaneId(0), 1);

        var queue = new ConcurrentQueue<Msg>();
        var seen = new List<Msg>();
        using var runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(IsolatedSettings.NewDirectory()));

        runtime.Submit(new Effect.RenameEntry(at, here, "old.txt", "new.txt"));
        WaitFor<Msg.RenameCompleted>(queue, seen);
        var rename = ReportBefore<Msg.RenameCompleted>(seen);
        Assert.Equal(OperationKind.Rename, rename.Kind);
        Assert.Equal(
            new OperationRecord(Path.Combine(here.Path, "old.txt"), Path.Combine(here.Path, "new.txt"), OperationOutcome.Ok),
            Assert.Single(rename.Records));

        seen.Clear();
        runtime.Submit(new Effect.CreateFolder(at, here));
        WaitFor<Msg.FolderCreated>(queue, seen);
        var folder = ReportBefore<Msg.FolderCreated>(seen);
        Assert.Equal(OperationKind.NewFolder, folder.Kind);
        Assert.Equal(Path.Combine(here.Path, "新しいフォルダー"), Assert.Single(folder.Records).Destination);
    }

    // ---- The log file --------------------------------------------------------------------------

    private static OperationReport Report(int id, params OperationRecord[] records) =>
        new(id, OperationKind.Move, new DateTime(2026, 12, 5, 14, 32, 10, 123), [.. records]);

    [Fact]
    public void Each_row_is_a_tab_separated_line_in_zrrs_order()
    {
        var log = new OperationLogFile(Path.Combine(root, "log"));

        log.Append(Report(
            7,
            new OperationRecord(@"C:\a\x.txt", @"C:\b\x.txt", OperationOutcome.Ok, Overwrote: true),
            new OperationRecord(@"C:\a\y.txt", @"C:\b\y.txt", OperationOutcome.Failed, "使用中\tです")));

        var lines = File.ReadAllLines(log.FilePath!);
        Assert.Equal(
            [
                "2026-12-05 14:32:10.123\t7\tMOVE\tOK\tC:\\a\\x.txt\tC:\\b\\x.txt\toverwrote",
                "2026-12-05 14:32:10.123\t7\tMOVE\tFAIL\tC:\\a\\y.txt\tC:\\b\\y.txt\t使用中 です",
            ],
            lines);
    }

    [Fact]
    public void A_full_log_is_rotated_and_an_unwritable_one_is_given_up_on_quietly()
    {
        var directory = Path.Combine(root, "log");
        var log = new OperationLogFile(directory, maxBytes: 10);
        var row = new OperationRecord(@"C:\a", @"C:\b", OperationOutcome.Ok);

        log.Append(Report(1, row));
        log.Append(Report(2, row));

        Assert.Contains("\t1\t", File.ReadAllText(log.FilePath! + ".1"));
        Assert.Contains("\t2\t", File.ReadAllText(log.FilePath!));

        // A file where the folder should be: nothing can be written, and nothing is thrown.
        var blocked = Path.Combine(root, "blocked");
        File.WriteAllText(blocked, "not a folder");
        new OperationLogFile(blocked).Append(Report(3, row));
    }
}
