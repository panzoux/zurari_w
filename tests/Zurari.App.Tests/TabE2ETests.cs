using System.Collections.Concurrent;
using System.IO;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.App.Tests;

/// <summary>Open a tab, walk into a folder in it, come back to the first one, close the second.</summary>
public class TabE2ETests
{
    private static void DrainUntil(MessageLoop loop, ConcurrentQueue<Msg> queue, Func<bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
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

    /// <summary>Where <paramref name="name"/> is listed in the focused column. A loop: LINQ is banned.</summary>
    private static int IndexOf(MessageLoop loop, string name)
    {
        var entries = loop.State.Focused.Columns[loop.State.Focused.FocusedColumn].Entries;
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Shows(MessageLoop loop, string folder, string cursorName) =>
        loop.State.Focused.FocusedColumnOrNull is { Load: LoadState.Loaded, Location: Location.RealDirectory shown } column
        && shown.Path == folder
        && column.CursorName == cursorName;

    [Fact]
    public void Each_tab_keeps_its_folder_and_cursor()
    {
        var root = TempDirectory.Create("zurari-tabs");
        var queue = new ConcurrentQueue<Msg>();
        var runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(IsolatedSettings.NewDirectory()));
        try
        {
            var sub = Path.Combine(root, "sub");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "inner.txt"), "inner");
            File.WriteAllText(Path.Combine(root, "a.txt"), "a");
            File.WriteAllText(Path.Combine(root, "z.txt"), "z");

            void RunEffect(Effect effect)
            {
                if (effect is Effect.ReadDirectory)
                {
                    runtime.Submit(effect);
                }
            }

            var loop = new MessageLoop(
                AppState.SinglePane([new Column(new Location.RealDirectory(root), Entries: [])]),
                RunEffect);
            loop.Dispatch(new Msg.Refresh());
            DrainUntil(loop, queue, () => IndexOf(loop, "z.txt") >= 0);
            loop.Dispatch(new Msg.CursorTo(loop.State.Focused.FocusedRef, IndexOf(loop, "z.txt")));

            loop.Dispatch(new Msg.NewTab());
            Assert.Equal(2, loop.State.TabCount);
            Assert.True(Shows(loop, root, "z.txt"));
            loop.Dispatch(new Msg.EnterDirectory(loop.State.Focused.FocusedRef, IndexOf(loop, "sub")));
            DrainUntil(loop, queue, () => Shows(loop, sub, "inner.txt"));

            loop.Dispatch(new Msg.CycleTab(-1));
            DrainUntil(loop, queue, () => Shows(loop, root, "z.txt"));
            Assert.Empty(loop.State.CheckInvariants());

            loop.Dispatch(new Msg.CycleTab(1));
            DrainUntil(loop, queue, () => Shows(loop, sub, "inner.txt"));

            loop.Dispatch(new Msg.CloseTab());
            DrainUntil(loop, queue, () => Shows(loop, root, "z.txt"));
            Assert.Equal(1, loop.State.TabCount);
            Assert.Empty(loop.State.CheckInvariants());
        }
        finally
        {
            runtime.Dispose();
            TempDirectory.Delete(root);
        }
    }
}
