using System.Collections.Concurrent;
using System.IO;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.App.Tests;

/// <summary>
/// 7c end to end through the real Runtime: an address typed in the wrong case resolves, the whole
/// chain from the drive list loads, and every ancestor's cursor lands on the folder below it.
/// </summary>
public class JumpE2ETests
{
    private static void DrainUntil(MessageLoop loop, ConcurrentQueue<Msg> queue, Func<bool> done, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && !done())
        {
            if (queue.TryDequeue(out var msg))
            {
                loop.Dispatch(msg);
            }
            else
            {
                Thread.Sleep(10);
            }
        }

        Assert.True(done(), "Timed out waiting for the expected state.");
    }

    private static bool AllLoaded(Pane pane)
    {
        foreach (var column in pane.Columns)
        {
            if (column.Load != LoadState.Loaded)
            {
                return false;
            }
        }

        return true;
    }

    [Fact]
    public void Ctrl_L_on_a_file_in_the_wrong_case_lands_on_it_with_the_chain_above()
    {
        var root = JumpResolver.RealCase(TempDirectory.Create("zurari-jump-e2e"));
        var queue = new ConcurrentQueue<Msg>();
        var runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(IsolatedSettings.NewDirectory()));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Deep", "Inner"));
            File.WriteAllText(Path.Combine(root, "Deep", "Inner", "Target.txt"), "x");
            File.WriteAllText(Path.Combine(root, "Deep", "Inner", "Other.txt"), "y");

            var loop = new MessageLoop(AppState.Initial, effect =>
            {
                if (effect is Effect.ReadDirectory or Effect.ResolveJump)
                {
                    runtime.Submit(effect);
                }
            });

            // The drive list first, as at startup: the jump keeps it as the chain's first column.
            loop.Dispatch(new Msg.Refresh());
            DrainUntil(loop, queue, () => loop.State.Focused.Columns[0].Load == LoadState.Loaded, TimeSpan.FromSeconds(10));

            loop.Dispatch(new Msg.BeginAddress());
            loop.Dispatch(new Msg.AddressTextChanged(Path.Combine(root, "deep", "INNER", "target.TXT").ToLowerInvariant()));
            loop.Dispatch(new Msg.EndAddress(Submit: true));

            var inner = Path.Combine(root, "Deep", "Inner");
            DrainUntil(
                loop,
                queue,
                () => loop.State.Focused.FocusedColumnOrNull is { Location: Location.RealDirectory d } c
                    && d.Path == inner
                    && AllLoaded(loop.State.Focused)
                    && c.CursorName == "Target.txt",
                TimeSpan.FromSeconds(15));

            var pane = loop.State.Focused;
            var focused = pane.FocusedColumn;
            Assert.IsType<Location.Drives>(pane.Columns[0].Location);
            Assert.Equal("Inner", pane.Columns[focused - 1].CursorName);
            Assert.Equal("Deep", pane.Columns[focused - 2].CursorName);
            Assert.Equal(inner, loop.State.History[0]);
            Assert.Null(loop.State.Address);
        }
        finally
        {
            runtime.Dispose();
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void A_missing_history_entry_is_a_notice_and_leaves_the_history()
    {
        var queue = new ConcurrentQueue<Msg>();
        var runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(IsolatedSettings.NewDirectory()));
        try
        {
            var gone = Path.Combine(Path.GetTempPath(), "zurari-jump-gone-" + Guid.NewGuid().ToString("N"));
            var loop = new MessageLoop(AppState.Initial with { History = [gone] }, effect =>
            {
                if (effect is Effect.ResolveJump)
                {
                    runtime.Submit(effect);
                }
            });

            loop.Dispatch(new Msg.OpenPicker(PickerKind.History));
            loop.Dispatch(new Msg.PickerConfirm());

            DrainUntil(loop, queue, () => loop.State.History.IsEmpty, TimeSpan.FromSeconds(10));
            Assert.Contains("履歴から削除しました", loop.State.Notice);
        }
        finally
        {
            runtime.Dispose();
        }
    }
}
