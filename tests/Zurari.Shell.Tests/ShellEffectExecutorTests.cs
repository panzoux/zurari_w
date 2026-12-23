using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.IO;
using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Shell.Tests;

[Collection(SharedRecycleBin.Name)]
public class ShellEffectExecutorTests
{
    private static string CreateTempDir() => TempDirectory.Create("zurari-shell-tests");

    private static Msg WaitForMsg(ConcurrentQueue<Msg> queue, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (queue.TryDequeue(out var msg))
            {
                // Each operation also reports itself first (7d) - see the report tests below.
                if (msg is Msg.OperationFinished)
                {
                    continue;
                }

                return msg;
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException("No message was posted within the timeout.");
    }

    /// <summary>The operation report (7d), which comes before the operation's own message.</summary>
    private static Msg.OperationFinished WaitForReport(ConcurrentQueue<Msg> queue)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (queue.TryDequeue(out var msg))
            {
                return Assert.IsType<Msg.OperationFinished>(msg);
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException("No report was posted within the timeout.");
    }

    [StaFact]
    public void A_delete_reports_a_row_per_target_and_a_purge_reports_as_one()
    {
        var dir = CreateTempDir();
        try
        {
            var first = Path.Combine(dir, "a.txt");
            var second = Path.Combine(dir, "b.txt");
            File.WriteAllText(first, "a");
            File.WriteAllText(second, "b");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.DeleteToRecycleBin(Col(0), new Location.RealDirectory(dir), [first]));
            var deleted = WaitForReport(queue);
            Assert.IsType<Msg.ShellOpCompleted>(WaitForMsg(queue, TimeSpan.FromSeconds(15)));

            Assert.Equal(OperationKind.Delete, deleted.Kind);
            Assert.Equal([new OperationRecord(first, null, OperationOutcome.Ok)], deleted.Records);

            executor.Submit(new Effect.DeleteToRecycleBin(Col(0), new Location.RealDirectory(dir), [second], Permanent: true));
            Assert.Equal(OperationKind.Purge, WaitForReport(queue).Kind);
            Assert.IsType<Msg.ShellOpCompleted>(WaitForMsg(queue, TimeSpan.FromSeconds(15)));
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void Undoing_a_copy_recycles_each_row_and_one_that_is_gone_fails_alone()
    {
        var dir = CreateTempDir();
        try
        {
            var copy = Path.Combine(dir, "copy.txt");
            var gone = Path.Combine(dir, "gone.txt");
            File.WriteAllText(copy, "x");
            var plan = new ReversalPlan(
                7,
                1,
                OperationKind.Copy,
                IsUndo: true,
                DateTime.Now,
                [
                    new ReversalItem(0, new Reversal.Recycle(gone), new OperationRecord(gone, null, OperationOutcome.Ok)),
                    new ReversalItem(1, new Reversal.Recycle(copy), new OperationRecord(copy, null, OperationOutcome.Ok)),
                ]);

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.RunReversals(plan));
            Assert.IsType<Msg.JobProgress>(WaitForMsg(queue, TimeSpan.FromSeconds(15)));
            var report = WaitForReport(queue);
            var done = Assert.IsType<Msg.JobCompleted>(WaitForMsg(queue, TimeSpan.FromSeconds(15)));

            Assert.Same(plan, report.Plan);
            Assert.Equal(OperationOutcome.Failed, report.Records[0].Outcome);
            Assert.Equal(OperationOutcome.Ok, report.Records[1].Outcome);
            Assert.False(File.Exists(copy));
            Assert.Equal([dir], done.AffectedDirs);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void A_drop_reports_its_rows_and_marks_a_name_already_taken()
    {
        var srcDir = CreateTempDir();
        var destDir = CreateTempDir();
        try
        {
            var fresh = Path.Combine(srcDir, "fresh.txt");
            var taken = Path.Combine(srcDir, "taken.txt");
            File.WriteAllText(fresh, "new");
            File.WriteAllText(taken, "new");
            File.WriteAllText(Path.Combine(destDir, "taken.txt"), "old");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue, suppressUi: true);
            executor.Submit(new Effect.ShellCopyOrMove(Col(0), new Location.RealDirectory(destDir), destDir, [fresh, taken], IsMove: false));

            var report = WaitForReport(queue);
            Assert.Equal(OperationKind.Copy, report.Kind);
            Assert.Equal(
                [
                    new OperationRecord(fresh, Path.Combine(destDir, "fresh.txt"), OperationOutcome.Ok),
                    new OperationRecord(taken, Path.Combine(destDir, "taken.txt"), OperationOutcome.Ok, Overwrote: true),
                ],
                report.Records);
        }
        finally
        {
            TempDirectory.Delete(srcDir);
            TempDirectory.Delete(destDir);
        }
    }

    [StaFact]
    public void DeleteToRecycleBin_of_temp_file_reports_completed_and_removes_file()
    {
        var dir = CreateTempDir();
        try
        {
            var filePath = Path.Combine(dir, "victim.txt");
            File.WriteAllText(filePath, "bye");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.DeleteToRecycleBin(Col(0), new Location.RealDirectory(dir), [filePath]));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(0, completed.At.Index);
            Assert.Equal(new Location.RealDirectory(dir), completed.ColumnLocation);
            Assert.Equal([dir], completed.AffectedDirs);
            Assert.False(File.Exists(filePath));
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    /// <summary>
    /// <see cref="PaneId"/>(0) is <c>default(PaneId)</c>, so every other assertion in this file - all
    /// against pane 0 - would pass even if the executor silently dropped
    /// <see cref="ColumnRef.Pane"/> and always reported back against the default. A non-default pane
    /// id is the only thing that can catch that.
    /// </summary>
    [StaFact]
    public void DeleteToRecycleBin_round_trips_a_non_default_pane_id()
    {
        var dir = CreateTempDir();
        try
        {
            var filePath = Path.Combine(dir, "victim.txt");
            File.WriteAllText(filePath, "bye");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            var at = new ColumnRef(new PaneId(3), 2);
            executor.Submit(new Effect.DeleteToRecycleBin(at, new Location.RealDirectory(dir), [filePath]));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(at, completed.At);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void DeleteToRecycleBin_with_Permanent_true_reports_completed_and_removes_file()
    {
        // Recycle-vs-permanent is not observable on %TEMP% (both remove the file); this only
        // verifies the Permanent flag does not break the happy path - the flag's actual effect
        // (omitting FOF_ALLOWUNDO) is a one-line code review item, not something a %TEMP% test can
        // distinguish from the recycle-bin path above.
        var dir = CreateTempDir();
        try
        {
            var filePath = Path.Combine(dir, "victim-permanent.txt");
            File.WriteAllText(filePath, "bye");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.DeleteToRecycleBin(Col(0), new Location.RealDirectory(dir), [filePath], Permanent: true));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(0, completed.At.Index);
            Assert.Equal(new Location.RealDirectory(dir), completed.ColumnLocation);
            Assert.Equal([dir], completed.AffectedDirs);
            Assert.False(File.Exists(filePath));
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void DeleteToRecycleBin_of_temp_directory_with_content_reports_completed_and_removes_it()
    {
        var dir = CreateTempDir();
        try
        {
            var subDir = Path.Combine(dir, "victim-dir");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "inner.txt"), "content");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.DeleteToRecycleBin(Col(0), new Location.RealDirectory(dir), [subDir]));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(0, completed.At.Index);
            Assert.Equal(new Location.RealDirectory(dir), completed.ColumnLocation);
            Assert.Equal([dir], completed.AffectedDirs);
            Assert.False(Directory.Exists(subDir));
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void DeleteToRecycleBin_of_nonexistent_path_reports_failure()
    {
        var dir = CreateTempDir();
        try
        {
            var missing = Path.Combine(dir, "does-not-exist-" + Guid.NewGuid() + ".txt");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.DeleteToRecycleBin(Col(2), new Location.RealDirectory(dir), [missing]));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var failed = Assert.IsType<Msg.ShellOpFailed>(msg);
            Assert.Equal(2, failed.At.Index);
            Assert.Equal(new Location.RealDirectory(dir), failed.ColumnLocation);
            Assert.False(string.IsNullOrEmpty(failed.Error));
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void DeleteToRecycleBin_of_two_temp_files_reports_completed_and_removes_both()
    {
        var dir = CreateTempDir();
        try
        {
            var filePath1 = Path.Combine(dir, "victim1.txt");
            var filePath2 = Path.Combine(dir, "victim2.txt");
            File.WriteAllText(filePath1, "bye1");
            File.WriteAllText(filePath2, "bye2");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue);
            executor.Submit(new Effect.DeleteToRecycleBin(Col(0), new Location.RealDirectory(dir), [filePath1, filePath2]));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(0, completed.At.Index);
            Assert.Equal(new Location.RealDirectory(dir), completed.ColumnLocation);
            Assert.Equal([dir], completed.AffectedDirs);
            Assert.False(File.Exists(filePath1));
            Assert.False(File.Exists(filePath2));
            Assert.Empty(queue);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void Dispose_returns_promptly_even_with_queued_work()
    {
        var dir = CreateTempDir();
        try
        {
            var queue = new ConcurrentQueue<Msg>();
            var executor = new ShellEffectExecutor(queue.Enqueue);
            for (var i = 0; i < 50; i++)
            {
                executor.Submit(new Effect.DeleteToRecycleBin(Col(i), new Location.RealDirectory(dir), [Path.Combine(dir, $"missing-{i}.txt")]));
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            executor.Dispose();
            sw.Stop();

            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Dispose took {sw.Elapsed}");
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [StaFact]
    public void ShellCopyOrMove_copy_of_temp_file_reports_completed_and_leaves_source_intact()
    {
        var srcDir = CreateTempDir();
        var destDir = CreateTempDir();
        try
        {
            var srcFile = Path.Combine(srcDir, "source.txt");
            File.WriteAllText(srcFile, "hello");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue, suppressUi: true);
            executor.Submit(new Effect.ShellCopyOrMove(Col(0), new Location.RealDirectory(destDir), destDir, [srcFile], IsMove: false));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(0, completed.At.Index);
            Assert.Equal(new Location.RealDirectory(destDir), completed.ColumnLocation);
            // A copy leaves the source untouched, so only the destination is affected.
            Assert.Equal([destDir], completed.AffectedDirs);
            Assert.True(File.Exists(srcFile));
            Assert.True(File.Exists(Path.Combine(destDir, "source.txt")));
        }
        finally
        {
            TempDirectory.Delete(srcDir);
            TempDirectory.Delete(destDir);
        }
    }

    [StaFact]
    public void ShellCopyOrMove_into_a_subdirectory_row_reports_completed_against_the_column_path()
    {
        var srcDir = CreateTempDir();
        var columnDir = CreateTempDir();
        try
        {
            var srcFile = Path.Combine(srcDir, "source.txt");
            File.WriteAllText(srcFile, "hello");

            var subDir = Path.Combine(columnDir, "row-target");
            Directory.CreateDirectory(subDir);

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue, suppressUi: true);
            // ColumnPath (columnDir) differs from DestPath (subDir): a row-granular drop onto a
            // directory row within the column, not the column's own background.
            executor.Submit(new Effect.ShellCopyOrMove(Col(0), new Location.RealDirectory(columnDir), subDir, [srcFile], IsMove: false));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(0, completed.At.Index);
            Assert.Equal(new Location.RealDirectory(columnDir), completed.ColumnLocation);
            // AffectedDirs is keyed by DestPath (the row that was actually dropped onto), not
            // ColumnPath - the row-target subdirectory is what changed, not the column background.
            Assert.Equal([subDir], completed.AffectedDirs);
            Assert.True(File.Exists(srcFile));
            Assert.True(File.Exists(Path.Combine(subDir, "source.txt")));
        }
        finally
        {
            TempDirectory.Delete(srcDir);
            TempDirectory.Delete(columnDir);
        }
    }

    [StaFact]
    public void ShellCopyOrMove_move_of_temp_file_reports_completed_and_removes_source()
    {
        var srcDir = CreateTempDir();
        var destDir = CreateTempDir();
        try
        {
            var srcFile = Path.Combine(srcDir, "source.txt");
            File.WriteAllText(srcFile, "hello");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue, suppressUi: true);
            executor.Submit(new Effect.ShellCopyOrMove(Col(0), new Location.RealDirectory(destDir), destDir, [srcFile], IsMove: true));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var completed = Assert.IsType<Msg.ShellOpCompleted>(msg);
            Assert.Equal(new Location.RealDirectory(destDir), completed.ColumnLocation);
            // A move also changes the source directory, so its parent is affected too.
            Assert.Equal([destDir, srcDir], completed.AffectedDirs);
            Assert.False(File.Exists(srcFile));
            Assert.True(File.Exists(Path.Combine(destDir, "source.txt")));
        }
        finally
        {
            TempDirectory.Delete(srcDir);
            TempDirectory.Delete(destDir);
        }
    }

    [StaFact]
    public void ShellCopyOrMove_of_nonexistent_source_reports_failure()
    {
        var destDir = CreateTempDir();
        try
        {
            var missing = Path.Combine(destDir, "does-not-exist-" + Guid.NewGuid() + ".txt");

            var queue = new ConcurrentQueue<Msg>();
            using var executor = new ShellEffectExecutor(queue.Enqueue, suppressUi: true);
            executor.Submit(new Effect.ShellCopyOrMove(Col(3), new Location.RealDirectory(destDir), destDir, [missing], IsMove: false));

            var msg = WaitForMsg(queue, TimeSpan.FromSeconds(15));
            var failed = Assert.IsType<Msg.ShellOpFailed>(msg);
            Assert.Equal(3, failed.At.Index);
            Assert.Equal(new Location.RealDirectory(destDir), failed.ColumnLocation);
            Assert.False(string.IsNullOrEmpty(failed.Error));
        }
        finally
        {
            TempDirectory.Delete(destDir);
        }
    }
}
