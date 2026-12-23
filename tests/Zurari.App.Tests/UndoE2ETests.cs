using System.Collections.Concurrent;
using System.IO;
using Zurari.Core;
using Zurari.Runtime;
using Zurari.Shell;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.App.Tests;

/// <summary>
/// 7e on real files in a temporary folder: every effect goes where <see cref="EffectRouting"/> sends
/// it, to the real executors, as <c>MainWindow.RunEffect</c> does.
/// </summary>
public sealed class UndoE2ETests : IDisposable
{
    private readonly string source = TempDirectory.Create("zurari-undo-src");
    private readonly string dest = TempDirectory.Create("zurari-undo-dst");
    private readonly ConcurrentQueue<Msg> queue = new();
    private readonly WorkerRuntime runtime;
    private readonly JobEngine jobs;
    private readonly ShellEffectExecutor shell;
    private readonly MessageLoop loop;

    public UndoE2ETests()
    {
        runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(IsolatedSettings.NewDirectory()));
        jobs = new JobEngine(queue.Enqueue);
        shell = new ShellEffectExecutor(queue.Enqueue);
        loop = new MessageLoop(
            AppState.SinglePane([new Column(new Location.RealDirectory(dest), Entries: [], Load: LoadState.Loaded)]),
            effect =>
            {
                // The user's own operations.log is not for tests.
                if (effect is Effect.AppendOperationLog)
                {
                    return;
                }

                switch (EffectRouting.For(effect))
                {
                    case EffectTarget.Runtime:
                        runtime.Submit(effect);
                        break;
                    case EffectTarget.Jobs:
                        jobs.Submit(effect);
                        break;
                    case EffectTarget.Shell:
                        shell.Submit(effect);
                        break;
                }
            });
    }

    public void Dispose()
    {
        runtime.Dispose();
        jobs.Dispose();
        shell.Dispose();
        TempDirectory.Delete(source);
        TempDirectory.Delete(dest);
    }

    private void DrainUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < deadline && !done())
        {
            if (queue.TryDequeue(out var msg))
            {
                loop.Dispatch(msg);
                Assert.Empty(loop.State.CheckInvariants());
            }
            else
            {
                Thread.Sleep(5);
            }
        }

        Assert.True(done(), "Timed out waiting for the expected state.");
    }

    private void Paste(bool isMove, params string[] paths)
    {
        var reports = loop.State.NextReportId;
        loop.Dispatch(new Msg.PasteRequested(Col(0), [.. paths], isMove));
        DrainUntil(() => loop.State.NextReportId > reports && loop.State.Jobs.IsEmpty);
    }

    /// <summary>Opens report <paramref name="id"/>, ticks everything and presses u; waits for the new report.</summary>
    private void Reverse(int id)
    {
        loop.Dispatch(new Msg.CloseReports());
        loop.Dispatch(new Msg.OpenReports());
        while (loop.State.ReportView!.ReportId != id)
        {
            loop.Dispatch(new Msg.ReportSwitch(1));
        }

        var reports = loop.State.NextReportId;
        loop.Dispatch(new Msg.ReportTickAll());
        loop.Dispatch(new Msg.ReportUndo());
        DrainUntil(() => loop.State.NextReportId > reports && loop.State.Jobs.IsEmpty);
        foreach (var record in loop.State.Reports[0].Records)
        {
            Assert.True(record.Outcome == OperationOutcome.Ok, record.Reason);
        }
    }

    private string Make(string name)
    {
        var path = Path.Combine(source, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);
        return path;
    }

    [Fact]
    public void A_move_is_undone_redone_and_undone_again()
    {
        var file = Make("a.txt");
        var inside = Make(@"dir\in.txt");
        Paste(isMove: true, file, Path.Combine(source, "dir"));
        Assert.False(File.Exists(file));

        Reverse(1);
        Assert.True(File.Exists(file));
        Assert.True(File.Exists(inside));

        Reverse(2);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(Path.Combine(dest, "dir", "in.txt")));

        Reverse(3);
        Assert.True(File.Exists(file));
        Assert.Empty(Directory.GetFileSystemEntries(dest));
    }

    [Fact]
    public void A_copy_goes_to_the_recycle_bin_and_is_copied_again()
    {
        var file = Make("a.txt");
        Paste(isMove: false, file);
        var copy = Path.Combine(dest, "a.txt");

        Reverse(1);
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(file));

        Reverse(2);
        Assert.Equal("a.txt", File.ReadAllText(copy));
    }

    [Fact]
    public void A_new_folder_and_its_rename_are_undone_one_after_the_other()
    {
        runtime.Submit(new Effect.CreateFolder(Col(0), new Location.RealDirectory(dest)));
        DrainUntil(() => loop.State.Reports.Length == 1);
        var made = Assert.Single(Directory.GetDirectories(dest));
        runtime.Submit(new Effect.RenameEntry(Col(0), new Location.RealDirectory(dest), Path.GetFileName(made), "named"));
        DrainUntil(() => loop.State.Reports.Length == 2);

        Reverse(2);
        Assert.Equal(made, Assert.Single(Directory.GetDirectories(dest)));
        Reverse(1);
        Assert.Empty(Directory.GetDirectories(dest));
        Reverse(4);
        Reverse(3);
        Assert.Equal("named", Path.GetFileName(Assert.Single(Directory.GetDirectories(dest))));
    }

    [Fact]
    public void Two_operations_back_a_blocked_row_asks_and_the_rest_goes()
    {
        var first = Make("1.txt");
        var second = Make("2.txt");
        var later = Make("later.txt");
        Paste(isMove: true, first, second);
        Paste(isMove: true, later);
        Reverse(2);
        File.WriteAllText(first, "taken");

        loop.Dispatch(new Msg.CloseReports());
        loop.Dispatch(new Msg.OpenReports());
        loop.Dispatch(new Msg.ReportSwitch(2));
        loop.Dispatch(new Msg.ReportTickAll());
        loop.Dispatch(new Msg.ReportUndo());
        DrainUntil(() => loop.State.ReportView?.Check is { IsAsking: true });
        loop.Dispatch(new Msg.ReversalAnswered(Go: true));
        DrainUntil(() => loop.State.Reports.Length == 4 && loop.State.Jobs.IsEmpty);

        Assert.Equal("taken", File.ReadAllText(first));
        Assert.True(File.Exists(Path.Combine(dest, "1.txt")));
        Assert.Equal("2.txt", File.ReadAllText(second));
    }
}
