using System.Collections.Concurrent;
using Zurari.Core;
using Zurari.Runtime;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Runtime.Tests;

/// <summary>
/// The persistence half of a collapsed section: <c>Transition</c> decides what is collapsed and
/// emits the set, and it comes back on the next read of the drive pane.
/// </summary>
public class CollapsedSectionsTests
{
    private static string CreateTempDir() => TempDirectory.Create("zurari-collapse");

    private static T WaitFor<T>(ConcurrentQueue<Msg> queue, TimeSpan timeout)
        where T : Msg
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (queue.TryDequeue(out var msg) && msg is T match)
            {
                return match;
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException($"No {typeof(T).Name} was posted within the timeout.");
    }

    [Fact]
    public void A_collapsed_section_is_written_to_settings()
    {
        var dir = CreateTempDir();
        try
        {
            var store = new UserSettingsStore(Path.Combine(dir, "cfg"));
            var queue = new ConcurrentQueue<Msg>();
            using var runtime = new WorkerRuntime(queue.Enqueue, settings: store);

            runtime.Submit(new Effect.SetCollapsedGroups([EntryGroups.Drives, EntryGroups.Trash]));

            // The effect reports nothing back, so wait for the file rather than for a message.
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (store.Load().CollapsedGroups is null && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(10);
            }

            Assert.Equal([EntryGroups.Drives, EntryGroups.Trash], store.Load().CollapsedGroups);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [Fact]
    public void Reading_the_drive_pane_reports_what_was_collapsed_last_time()
    {
        var dir = CreateTempDir();
        try
        {
            var settingsDir = Path.Combine(dir, "cfg");
            new UserSettingsStore(settingsDir).Save(new UserSettings(CollapsedGroups: [EntryGroups.Drives]));

            var queue = new ConcurrentQueue<Msg>();
            using var runtime = new WorkerRuntime(queue.Enqueue, settings: new UserSettingsStore(settingsDir));

            runtime.Submit(new Effect.ReadDirectory(Col(0), Location.Drives.Instance));

            // The listing arrives first; what is hidden in it follows, because a section cannot be
            // collapsed before its rows exist.
            WaitFor<Msg.DirectoryLoaded>(queue, TimeSpan.FromSeconds(10));
            var restored = WaitFor<Msg.CollapsedGroupsRestored>(queue, TimeSpan.FromSeconds(10));

            Assert.Equal(0, restored.At.Index);
            Assert.Equal([EntryGroups.Drives], restored.Groups);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    /// <summary>
    /// The file seeds the session and nothing more. After the first read the state carries the
    /// collapse - a refresh preserves it - so asking the file again could only lose a change the user
    /// just made and has not finished being written.
    /// </summary>
    [Fact]
    public void The_stored_set_is_applied_once_and_a_refresh_does_not_ask_again()
    {
        var dir = CreateTempDir();
        try
        {
            var settingsDir = Path.Combine(dir, "cfg");
            new UserSettingsStore(settingsDir).Save(new UserSettings(CollapsedGroups: [EntryGroups.Drives]));

            var queue = new ConcurrentQueue<Msg>();
            using var runtime = new WorkerRuntime(
                queue.Enqueue, settings: new UserSettingsStore(settingsDir));

            runtime.Submit(new Effect.ReadDirectory(Col(0), Location.Drives.Instance));
            WaitFor<Msg.CollapsedGroupsRestored>(queue, TimeSpan.FromSeconds(10));

            runtime.Submit(new Effect.ReadDirectory(Col(0), Location.Drives.Instance));
            WaitFor<Msg.DirectoryLoaded>(queue, TimeSpan.FromSeconds(10));

            Thread.Sleep(100);
            Assert.DoesNotContain(queue, m => m is Msg.CollapsedGroupsRestored);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [Fact]
    public void An_ordinary_directory_read_says_nothing_about_sections()
    {
        var dir = CreateTempDir();
        try
        {
            var queue = new ConcurrentQueue<Msg>();
            using var runtime = new WorkerRuntime(
                queue.Enqueue, settings: new UserSettingsStore(Path.Combine(dir, "cfg")));

            runtime.Submit(new Effect.ReadDirectory(Col(0), new Location.RealDirectory(dir)));
            WaitFor<Msg.DirectoryLoaded>(queue, TimeSpan.FromSeconds(10));

            Thread.Sleep(100);
            Assert.DoesNotContain(queue, m => m is Msg.CollapsedGroupsRestored);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    /// <summary>
    /// The view options are written when they change; reading them back is the App's job (it names the
    /// pane), so the first drive read posts only the collapsed sections.
    /// </summary>
    [Fact]
    public void The_view_options_are_written_per_position_and_no_view_is_posted_back()
    {
        var dir = CreateTempDir();
        try
        {
            var settingsDir = Path.Combine(dir, "cfg");
            var store = new UserSettingsStore(settingsDir);
            var queue = new ConcurrentQueue<Msg>();
            using var runtime = new WorkerRuntime(queue.Enqueue, settings: store);

            runtime.Submit(new Effect.SetPaneViews([new ViewOptions(new SortOrder(SortMode.Size, Descending: true, DirectoriesFirst: false), ShowHidden: true)]));

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (store.Load().PaneViews is null && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(10);
            }

            var stored = Assert.Single(store.Load().EffectivePaneViews());
            Assert.Equal("Size", stored.SortMode);
            Assert.True(stored.SortDescending);
            Assert.False(stored.DirectoriesFirst);

            Assert.Equal(
                new ViewOptions(new SortOrder(SortMode.Size, Descending: true, DirectoriesFirst: false), ShowHidden: true),
                WorkerRuntime.ReadViewOptions(stored));

            // The App names each pane's view itself; the Runtime no longer guesses which pane that is.
            runtime.Submit(new Effect.ReadDirectory(Col(0), Location.Drives.Instance));
            WaitFor<Msg.CollapsedGroupsRestored>(queue, TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(queue, m => m is Msg.ViewRestored);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    /// <summary>
    /// The mode is stored by name, so renaming or reordering the enum cannot silently reinterpret an
    /// old settings file as a different mode. An unreadable value falls back rather than throwing.
    /// </summary>
    [Fact]
    public void An_unrecognized_stored_mode_falls_back_to_the_default()
    {
        var view = WorkerRuntime.ReadViewOptions(new PaneViewSettings("ByVibes", null, null, null));

        Assert.Equal(SortOrder.Default.Mode, view.Sort.Mode);
        Assert.Equal(ViewOptions.Default, view with { Sort = view.Sort with { Mode = SortOrder.Default.Mode } });
    }

    /// <summary>
    /// Two workers could run two settings effects in either order and save the older snapshot last.
    /// They go through one serial writer, so the last one submitted is the last one stored.
    /// </summary>
    [Fact]
    public void Settings_effects_are_stored_in_submission_order()
    {
        for (var round = 0; round < 5; round++)
        {
            var dir = CreateTempDir();
            try
            {
                var store = new UserSettingsStore(Path.Combine(dir, "cfg"));
                var runtime = new WorkerRuntime(new ConcurrentQueue<Msg>().Enqueue, settings: store);
                for (var i = 0; i < 50; i++)
                {
                    var mode = i % 2 == 0 ? SortMode.Size : SortMode.Name;
                    runtime.Submit(new Effect.SetPaneViews(
                        [new ViewOptions(new SortOrder(mode, Descending: i % 3 == 0, DirectoriesFirst: i % 5 == 0), ShowHidden: i % 7 == 0)]));
                }

                // Dispose drains the writer, so what is stored is what was written last.
                runtime.Dispose();

                var last = Assert.Single(store.Load().EffectivePaneViews());
                Assert.Equal("Name", last.SortMode);
                Assert.Equal(49 % 3 == 0, last.SortDescending);
                Assert.Equal(49 % 5 == 0, last.DirectoriesFirst);
                Assert.Equal(49 % 7 == 0, last.ShowHidden);
            }
            finally
            {
                TempDirectory.Delete(dir);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Hiding_the_preview_is_remembered(bool hidden)
    {
        var dir = CreateTempDir();
        try
        {
            var store = new UserSettingsStore(Path.Combine(dir, "cfg"));
            var runtime = new WorkerRuntime(new ConcurrentQueue<Msg>().Enqueue, settings: store);

            runtime.Submit(new Effect.SetPreviewHidden(hidden));
            runtime.Dispose();

            Assert.Equal(hidden, store.Load().PreviewHidden);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Hiding_the_tab_bar_is_remembered(bool hidden)
    {
        var dir = CreateTempDir();
        try
        {
            var store = new UserSettingsStore(Path.Combine(dir, "cfg"));
            var runtime = new WorkerRuntime(new ConcurrentQueue<Msg>().Enqueue, settings: store);

            runtime.Submit(new Effect.SetTabBarHidden(hidden));
            runtime.Dispose();

            Assert.Equal(hidden, store.Load().TabBarHidden);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }

    [Fact]
    public void Saving_pane_views_records_whether_the_split_is_open()
    {
        var dir = CreateTempDir();
        try
        {
            var store = new UserSettingsStore(Path.Combine(dir, "cfg"));
            var runtime = new WorkerRuntime(new ConcurrentQueue<Msg>().Enqueue, settings: store);

            runtime.Submit(new Effect.SetPaneViews([ViewOptions.Default, ViewOptions.Default]));
            runtime.Dispose();
            Assert.True(store.Load().SplitOpen);

            runtime = new WorkerRuntime(new ConcurrentQueue<Msg>().Enqueue, settings: store);
            runtime.Submit(new Effect.SetPaneViews([ViewOptions.Default]));
            runtime.Dispose();
            Assert.False(store.Load().SplitOpen);
        }
        finally
        {
            TempDirectory.Delete(dir);
        }
    }
}
