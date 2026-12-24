using System.Collections.Concurrent;
using System.IO;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.App.Tests;

/// <summary>Two tabs on real folders, saved, the runtime closed, and brought back in a new one.</summary>
public class SessionE2ETests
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

    private static bool Shows(MessageLoop loop, string folder, string cursorName) =>
        loop.State.Focused.FocusedColumnOrNull is { Load: LoadState.Loaded, Location: Location.RealDirectory shown } column
        && shown.Path == folder
        && column.CursorName == cursorName;

    private static MessageLoop NewLoop(WorkerRuntime runtime) => new(
        AppState.Initial,
        effect =>
        {
            if (effect is Effect.ReadDirectory or Effect.ResolveJump)
            {
                runtime.Submit(effect);
            }
        });

    [Fact]
    public void The_tabs_of_one_run_come_back_in_the_next()
    {
        var root = TempDirectory.Create("zurari-session");
        var settingsDirectory = IsolatedSettings.NewDirectory();
        try
        {
            // Spelled as the resolver will spell it (a temp path may hold a short 8.3 name).
            var folder = JumpResolver.RealCase(root);
            var sub = Path.Combine(folder, "sub");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "a.txt"), "a");
            File.WriteAllText(Path.Combine(sub, "inner.txt"), "inner");
            File.WriteAllText(Path.Combine(folder, "a.txt"), "a");
            File.WriteAllText(Path.Combine(folder, "z.txt"), "z");

            var queue = new ConcurrentQueue<Msg>();
            using (var runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(settingsDirectory)))
            {
                var loop = NewLoop(runtime);
                loop.Dispatch(new Msg.Refresh());
                loop.Dispatch(new Msg.JumpResolved(loop.State.Focused.Id, folder, "z.txt"));
                DrainUntil(loop, queue, () => Shows(loop, folder, "z.txt"));
                loop.Dispatch(new Msg.NewTab());
                loop.Dispatch(new Msg.JumpResolved(loop.State.Focused.Id, sub, "inner.txt"));
                DrainUntil(loop, queue, () => Shows(loop, sub, "inner.txt"));

                // As on closing: submitted, then disposed at once.
                runtime.Submit(new Effect.SaveSession(SessionSnapshot.From(loop.State)));
            }

            var session = new SessionStore(settingsDirectory).Load();
            Assert.NotNull(session);

            var answers = new ConcurrentQueue<Msg>();
            using var next = new WorkerRuntime(answers.Enqueue, settings: new UserSettingsStore(settingsDirectory));
            var restored = NewLoop(next);
            foreach (var msg in SplitLayout.StartupMsgs(new UserSettings(), restored.State.Focused.Id, session))
            {
                restored.Dispatch(msg);
            }

            Assert.Equal(2, restored.State.TabCount);
            DrainUntil(restored, answers, () => Shows(restored, sub, "inner.txt"));
            restored.Dispatch(new Msg.CycleTab(-1));
            DrainUntil(restored, answers, () => Shows(restored, folder, "z.txt"));
            Assert.Empty(restored.State.CheckInvariants());
        }
        finally
        {
            TempDirectory.Delete(root);
            TempDirectory.Delete(settingsDirectory);
        }
    }
}
