using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Core.Tests;

/// <summary>Handing the selection to kbddnd, which drops it on a window picked from the keyboard.</summary>
public class SendToWindowTests
{
    private static readonly Location Here = new Location.RealDirectory(@"C:\here");

    private static AppState With(Location location, int cursor, params Entry[] entries) =>
        AppState.SinglePane([new Column(location, [.. entries], Cursor: cursor, Load: LoadState.Loaded)]);

    [Fact]
    public void Sends_the_entry_under_the_cursor()
    {
        var state = With(Here, 1, new Entry("sub", EntryKind.Directory), new Entry("notes.txt", EntryKind.File));

        var (_, effects) = Transition.Apply(state, new Msg.SendToWindow());

        Assert.Equal([@"C:\here\notes.txt"], Assert.Single(TestEffects.Of<Effect.SendToWindow>(effects)).Paths);
    }

    [Fact]
    public void Sends_the_marked_entries_instead_of_the_cursor_entry()
    {
        var state = With(
            Here,
            2,
            new Entry("sub", EntryKind.Directory, IsMarked: true),
            new Entry("a.txt", EntryKind.File, IsMarked: true),
            new Entry("b.txt", EntryKind.File));

        var (_, effects) = Transition.Apply(state, new Msg.SendToWindow());

        Assert.Equal(
            [@"C:\here\sub", @"C:\here\a.txt"],
            Assert.Single(TestEffects.Of<Effect.SendToWindow>(effects)).Paths);
    }

    [Fact]
    public void Refuses_with_a_notice_where_there_are_no_real_files()
    {
        var state = With(Location.Drives.Instance, 0, new Entry("C:", EntryKind.Drive, Group: EntryGroups.Drives));

        var (next, effects) = Transition.Apply(state, new Msg.SendToWindow());

        Assert.Empty(effects);
        Assert.Equal("ここからは送れません", next.Notice);
    }

    [Fact]
    public void An_empty_folder_sends_nothing()
    {
        var (next, effects) = Transition.Apply(With(Here, 0), new Msg.SendToWindow());

        Assert.Empty(effects);
        Assert.Null(next.Notice);
    }
}
