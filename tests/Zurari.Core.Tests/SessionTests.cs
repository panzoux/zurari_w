using System.Collections.Immutable;
using Zurari.Core;

namespace Zurari.Core.Tests;

/// <summary>Saving the open tabs and bringing them back (7f.6).</summary>
public class SessionTests
{
    private static readonly ViewOptions Hidden = new(new SortOrder(SortMode.Size, true, false), true);

    private static Column Files(string path, params string[] names) => new(
        new Location.RealDirectory(path),
        [.. Array.ConvertAll(names, name => new Entry(name, EntryKind.File))],
        Cursor: names.Length > 0 ? 0 : -1,
        Load: LoadState.Loaded);

    private static Column Drives() => new(
        Location.Drives.Instance, [new Entry(@"C:\", EntryKind.Drive)], Cursor: 0, Load: LoadState.Loaded);

    private static AppState Browsing() => AppState.SinglePane([Drives(), Files(@"C:\a", "x.txt", "y.txt")], 1);

    private static (AppState State, IReadOnlyList<Effect> Effects) Step(AppState state, Msg msg)
    {
        var result = Transition.Apply(state, msg);
        Assert.Empty(result.State.CheckInvariants());
        return result;
    }

    private static SessionPane Saved(string? folder, string? cursor = null) => new(folder, cursor, ViewOptions.Default);

    private static SessionTab Tab(params SessionPane[] panes) => new([.. panes], 0);

    private static SessionSnapshot Session(int active, params SessionTab[] tabs) => new([.. tabs], active);

    /// <summary>Tab 0 on a folder, tab 1 split with the bin and the drive list, tab 2 on a folder.</summary>
    private static SessionSnapshot Three(int active) => Session(
        active,
        Tab(Saved(@"C:\a", "x.txt")),
        new SessionTab([new SessionPane(@"C:\b", null, Hidden), Saved(null)], 1),
        Tab(Saved(@"D:\c\d", "z")));

    [Fact]
    public void A_live_pane_is_saved_as_its_focused_folder_cursor_and_view()
    {
        var state = Step(Browsing(), new Msg.CursorDown(new ColumnRef(new PaneId(0), 1))).State;

        var session = SessionSnapshot.From(state);

        Assert.Equal(Session(0, Tab(Saved(@"C:\a", "y.txt"))), session);
    }

    [Fact]
    public void Split_and_parked_tabs_are_saved_in_bar_order()
    {
        var state = Step(Browsing(), new Msg.ToggleSplit()).State;
        state = Step(state, new Msg.NewTab()).State;
        state = Step(state, new Msg.CycleTab(-1)).State;

        var session = SessionSnapshot.From(state);

        Assert.Equal(0, session.ActiveTabIndex);
        Assert.Equal(2, session.Tabs.Length);
        foreach (var tab in session.Tabs)
        {
            Assert.Equal(0, tab.FocusedPane);
            Assert.Equal([Saved(@"C:\a", "x.txt"), Saved(@"C:\a", "x.txt")], tab.Panes);
        }
    }

    [Fact]
    public void The_drive_list_and_the_recycle_bin_have_no_folder()
    {
        var bin = new Column(Location.RecycleBin.Instance, [new Entry("$R1", EntryKind.File)], 0, Load: LoadState.Loaded);

        Assert.Equal(Saved(null), SessionSnapshot.From(AppState.SinglePane([Drives()])).Tabs[0].Panes[0]);
        Assert.Equal(Saved(null), SessionSnapshot.From(AppState.SinglePane([Drives(), bin], 1)).Tabs[0].Panes[0]);
    }

    [Fact]
    public void A_column_still_loading_keeps_the_cursor_it_is_on_its_way_to()
    {
        var loading = new Column(new Location.RealDirectory(@"C:\b\c"), Entries: []);
        var state = AppState.SinglePane([loading]).RememberCursor(loading.Location, "deep.txt");

        Assert.Equal(Saved(@"C:\b\c", "deep.txt"), SessionSnapshot.From(state).Tabs[0].Panes[0]);
    }

    [Fact]
    public void Restoring_replaces_the_tabs_and_only_the_active_one_reads_and_jumps()
    {
        var (state, effects) = Step(Browsing(), new Msg.RestoreSession(Three(1)));

        Assert.Equal(3, state.TabCount);
        Assert.Equal(1, state.ActiveTabIndex);
        Assert.Equal(1, state.FocusedPane);
        Assert.Equal(new TabId(2), state.ActiveTab);
        Assert.Equal(Hidden, state.Panes[0].View);

        // The one owed jump of the active tab, and the drive list of each of its panes.
        var jump = Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects));
        Assert.Equal(new Effect.ResolveJump(state.Panes[0].Id, @"C:\b", null), jump);
        var reads = TestEffects.Of<Effect.ReadDirectory>(effects);
        Assert.Equal(2, reads.Count);
        Assert.All(reads, read => Assert.True(state.IndexOfPane(read.At.Pane) >= 0));
        Assert.Equal(3, effects.Count);

        // Ids the replaced tab had are not handed out again.
        Assert.Null(state.PaneOf(new PaneId(0)));
    }

    [Fact]
    public void A_tab_not_yet_visited_asks_its_jumps_when_first_activated()
    {
        var state = Step(Browsing(), new Msg.RestoreSession(Three(1))).State;

        var (next, effects) = Step(state, new Msg.ActivateTabAt(2));

        Assert.Equal(
            new Effect.ResolveJump(next.Panes[0].Id, @"D:\c\d", null, Reveal: "z"),
            Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void What_is_restored_is_saved_the_same_even_for_tabs_never_visited(int active)
    {
        var state = Step(Browsing(), new Msg.RestoreSession(Three(active))).State;

        Assert.Equal(Three(active), SessionSnapshot.From(state));
    }

    [Fact]
    public void A_folder_that_has_gone_leaves_its_pane_on_the_drive_list_with_a_notice()
    {
        var state = Step(Browsing(), new Msg.RestoreSession(Session(0, Tab(Saved(@"E:\gone"))))).State;

        state = Step(state, new Msg.JumpFailed(state.Panes[0].Id, @"E:\gone", "見つかりません")).State;

        Assert.Equal("見つかりません", state.Notice);
        Assert.IsType<Location.Drives>(Assert.Single(state.Panes[0].Columns).Location);
        Assert.Equal(Session(0, Tab(Saved(null))), SessionSnapshot.From(state));
    }

    [Fact]
    public void A_preview_still_loading_in_a_replaced_pane_is_cancelled()
    {
        var state = Browsing();
        state = state.WithPane(state.Focused with { Preview = PreviewState.Initial with { Kind = PreviewKind.Loading, Generation = 4 } });

        var effects = Transition.Apply(state, new Msg.RestoreSession(Three(0))).Effects;

        Assert.Equal(new Effect.CancelPreview(new PaneId(0), 4), Assert.Single(TestEffects.Of<Effect.CancelPreview>(effects)));
    }

    [Fact]
    public void Every_drive_list_keeps_the_collapsed_sections()
    {
        var state = Step(Browsing(), new Msg.CollapsedGroupsRestored(new ColumnRef(new PaneId(0), 0), ["drives"])).State;

        state = Step(state, new Msg.RestoreSession(Three(0))).State;

        Assert.Contains("drives", state.Panes[0].Columns[0].CollapsedGroups);
        Assert.Contains("drives", state.OtherTabs[0].Panes[0].Columns[0].CollapsedGroups);
    }

    [Fact]
    public void A_session_with_nothing_in_it_is_ignored()
    {
        var start = Browsing();
        SessionSnapshot[] empty = [Session(0), new(default, 3), Session(0, Tab(), new SessionTab(default, 0))];

        foreach (var session in empty)
        {
            var (state, effects) = Step(start, new Msg.RestoreSession(session));

            Assert.Same(start, state);
            Assert.Empty(effects);
        }
    }

    [Fact]
    public void Tabs_without_panes_are_dropped_and_the_one_before_the_active_one_takes_its_place()
    {
        var session = Session(2, Tab(Saved(@"C:\1")), Tab(Saved(@"C:\2")), Tab(), Tab(Saved(@"C:\4")));

        var state = Step(Browsing(), new Msg.RestoreSession(session)).State;

        Assert.Equal(3, state.TabCount);
        Assert.Equal(1, state.ActiveTabIndex);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(99, 1)]
    public void Indices_out_of_range_are_clamped_and_extra_panes_cut(int stored, int expected)
    {
        var wide = new SessionTab([Saved(@"C:\1"), Saved(@"C:\2"), Saved(@"C:\3")], stored);

        var state = Step(Browsing(), new Msg.RestoreSession(Session(stored, wide, wide))).State;

        Assert.Equal(expected, state.ActiveTabIndex);
        Assert.Equal(expected, state.FocusedPane);
        Assert.Equal(2, state.Panes.Length);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(19, 19)]
    [InlineData(20, 19)]
    [InlineData(29, 19)]
    public void More_tabs_than_the_cap_are_cut_keeping_the_active_one(int stored, int expected)
    {
        var tabs = new SessionTab[30];
        for (var i = 0; i < tabs.Length; i++)
        {
            tabs[i] = Tab(Saved(@"C:\" + i));
        }

        var state = Step(Browsing(), new Msg.RestoreSession(Session(stored, tabs))).State;

        Assert.Equal(AppState.MaxTabs, state.TabCount);
        Assert.Equal(expected, state.ActiveTabIndex);
        Assert.Equal(@"C:\" + stored, SessionSnapshot.From(state).Tabs[expected].Panes[0].Folder);
    }
}
