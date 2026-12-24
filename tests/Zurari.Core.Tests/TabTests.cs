using System.Collections.Immutable;
using Zurari.Core;

namespace Zurari.Core.Tests;

public class TabTests
{
    private static readonly TabId First = new(0);

    private static Column Folder(string path, params Entry[] entries) => new(
        new Location.RealDirectory(path),
        [.. entries],
        Cursor: entries.Length > 0 ? 0 : -1,
        Load: LoadState.Loaded);

    private static Column Files(string path, params string[] names) =>
        Folder(path, Array.ConvertAll(names, name => new Entry(name, EntryKind.File)));

    private static Column Drives(params Entry[] entries) => new(
        Location.Drives.Instance, [.. entries], Cursor: entries.Length > 0 ? 0 : -1, Load: LoadState.Loaded);

    private static AppState Browsing() =>
        AppState.SinglePane([Drives(new Entry(@"C:\", EntryKind.Drive)), Files(@"C:\a", "x.txt", "y.txt")], 1);

    /// <summary>Applies <paramref name="msg"/> and requires the result to be valid.</summary>
    private static (AppState State, IReadOnlyList<Effect> Effects) Step(AppState state, Msg msg)
    {
        var result = Transition.Apply(state, msg);
        Assert.Empty(result.State.CheckInvariants());
        return result;
    }

    private static AppState Then(AppState state, params Msg[] msgs)
    {
        foreach (var msg in msgs)
        {
            state = Step(state, msg).State;
        }

        return state;
    }

    /// <summary>Tabs 0, 1, 2 in bar order, the last one on screen.</summary>
    private static AppState ThreeTabs() => Then(Browsing(), new Msg.NewTab(), new Msg.NewTab());

    private static int[] BarIds(AppState state)
    {
        var ids = new List<int>();
        foreach (var tab in state.OtherTabs)
        {
            ids.Add(tab.Id.Value);
        }

        ids.Insert(state.ActiveTabIndex, state.ActiveTab.Value);
        return [.. ids];
    }

    [Fact]
    public void A_new_tab_is_a_copy_right_of_the_current_one_with_fresh_pane_ids()
    {
        var start = Then(Browsing(), new Msg.ToggleSplit());

        var (state, _) = Step(start, new Msg.NewTab());

        Assert.Equal([0, 1], BarIds(state));
        Assert.Equal(new TabId(1), state.ActiveTab);
        Assert.Equal(2, state.Panes.Length);
        Assert.Equal(start.FocusedPane, state.FocusedPane);
        for (var p = 0; p < 2; p++)
        {
            Assert.Equal(new PaneId(p + 2), state.Panes[p].Id);
            Assert.Equal(start.Panes[p].View, state.Panes[p].View);
            Assert.Equal(start.Panes[p].FocusedColumn, state.Panes[p].FocusedColumn);
            Assert.Equal(start.Panes[p].Columns.Length, state.Panes[p].Columns.Length);
        }

        Assert.Equal(new PaneId(0), Assert.Single(state.OtherTabs).Panes[0].Id);
        Assert.Equal(4, state.NextPaneId);
    }

    [Fact]
    public void A_new_tab_goes_right_of_the_current_one_not_to_the_end()
    {
        var state = Then(ThreeTabs(), new Msg.ActivateTab(First), new Msg.NewTab());

        Assert.Equal([0, 3, 1, 2], BarIds(state));
        Assert.Equal(1, state.ActiveTabIndex);
    }

    [Fact]
    public void A_copy_has_no_marks_and_the_original_keeps_them()
    {
        var start = Then(Browsing(), new Msg.ToggleMark(new ColumnRef(new PaneId(0), 1), 1));

        var state = Then(start, new Msg.NewTab());

        Assert.DoesNotContain(state.Focused.Columns[1].AllEntries, e => e.IsMarked);
        Assert.Contains(state.OtherTabs[0].Panes[0].Columns[1].AllEntries, e => e.IsMarked);
    }

    [Fact]
    public void A_copy_reads_the_columns_that_are_still_loading_and_loads_its_own_preview()
    {
        var start = AppState.SinglePane(
            [Files(@"C:\a", "x.txt"), new Column(new Location.RealDirectory(@"C:\b"), [])], 0);

        var (state, effects) = Step(start, new Msg.NewTab());

        var read = Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects));
        Assert.Equal(state.Focused.Ref(1), read.At);
        var load = Assert.Single(TestEffects.Of<Effect.LoadPreview>(effects));
        Assert.Equal(state.Focused.Id, load.Pane);
    }

    [Fact]
    public void A_copy_of_a_pane_that_owes_a_refresh_reads_every_column_again()
    {
        var start = Then(Browsing(), new Msg.BeginSearch(), new Msg.Refresh());
        Assert.True(start.Focused.NeedsRefresh);

        var (state, effects) = Step(start, new Msg.NewTab());

        var reads = TestEffects.Of<Effect.ReadDirectory>(effects);
        Assert.Equal(2, reads.Count);
        Assert.All(reads, r => Assert.Equal(state.Focused.Id, r.At.Pane));
        Assert.All(state.Focused.Columns, c => Assert.Equal(LoadState.Loading, c.Load));
        var parked = state.OtherTabs[0].Panes[0];
        Assert.False(parked.NeedsRefresh);
        Assert.All(parked.Columns, c => Assert.Equal(LoadState.Loaded, c.Load));
    }

    [Fact]
    public void There_are_at_most_twenty_tabs()
    {
        var state = Browsing();
        while (state.TabCount < AppState.MaxTabs)
        {
            state = Then(state, new Msg.NewTab());
        }

        var (after, effects) = Step(state, new Msg.NewTab());

        Assert.Empty(effects);
        Assert.Equal("タブはこれ以上開けません (最大 20)", after.Notice);
        Assert.Equal(state with { Notice = after.Notice }, after);
    }

    [Fact]
    public void The_last_tab_is_not_closed()
    {
        var start = Browsing();

        var (state, effects) = Step(start, new Msg.CloseTab());

        Assert.Empty(effects);
        Assert.Equal("最後のタブは閉じられません", state.Notice);
        Assert.Equal(start with { Notice = state.Notice }, state);
        Assert.Same(start, Step(start, new Msg.CloseTab(new TabId(9))).State);
    }

    [Theory]
    [InlineData(0, 1, 1, 2)]
    [InlineData(1, 2, 0, 2)]
    [InlineData(2, 1, 0, 1)]
    public void Closing_the_current_tab_shows_its_right_neighbour_else_the_left(int closed, int shown, params int[] bar)
    {
        var start = Then(ThreeTabs(), new Msg.ActivateTabAt(closed));

        var state = Then(start, new Msg.CloseTab());

        Assert.Equal(new TabId(shown), state.ActiveTab);
        Assert.Equal(bar, BarIds(state));
        Assert.Equal(new TabId(closed), Assert.Single(state.ClosedTabs).Id);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(2, 0, 1)]
    public void Closing_a_parked_tab_on_either_side_leaves_the_screen_alone(int closed, params int[] bar)
    {
        var start = Then(ThreeTabs(), new Msg.ActivateTabAt(1));

        var (state, effects) = Step(start, new Msg.CloseTab(new TabId(closed)));

        Assert.Empty(effects);
        Assert.Equal(new TabId(1), state.ActiveTab);
        Assert.True(start.Panes == state.Panes);
        Assert.Equal(bar, BarIds(state));
    }

    [Fact]
    public void A_closed_tab_keeps_folders_and_views_but_no_listings()
    {
        var start = Then(
            Browsing(), new Msg.ToggleHiddenFiles(), new Msg.ToggleSplit(), new Msg.NewTab(),
            new Msg.CursorDown(new ColumnRef(new PaneId(2), 1)));

        var state = Then(start, new Msg.CloseTab());

        var closed = Assert.Single(state.ClosedTabs);
        Assert.Equal(2, closed.Panes.Length);
        Assert.Equal(2, closed.PendingJumps.Length);
        Assert.Equal(new PendingJump(@"C:\a", "y.txt"), closed.PendingJumps[0]);
        Assert.Equal(new PendingJump(@"C:\a", "x.txt"), closed.PendingJumps[1]);
        for (var p = 0; p < 2; p++)
        {
            var pane = closed.Panes[p];
            Assert.Equal(start.Panes[p].Id, pane.Id);
            Assert.Equal(start.Panes[p].View, pane.View);
            Assert.Equal(0, pane.FocusedColumn);
            var column = Assert.Single(pane.Columns);
            Assert.Equal(Location.Drives.Instance, column.Location);
            Assert.Empty(column.AllEntries);
            Assert.Equal(PreviewState.Initial, pane.Preview);
        }
    }

    [Fact]
    public void A_closed_tab_keeps_a_jump_it_still_owes_and_owes_none_from_the_drive_list()
    {
        var owed = new PendingJump(@"D:\owed", "z");
        var split = Then(Browsing(), new Msg.ToggleSplit(), new Msg.FocusColumn(new ColumnRef(new PaneId(1), 0)));
        var start = split with { LiveJumps = [owed, null] };

        var state = Then(start, new Msg.NewTab(), new Msg.CloseTab(First));

        var closed = Assert.Single(state.ClosedTabs);
        Assert.Equal(owed, closed.PendingJumps[0]);
        Assert.Null(closed.PendingJumps[1]);
    }

    [Fact]
    public void Only_ten_closed_tabs_are_kept_newest_first()
    {
        var state = Browsing();
        for (var i = 0; i < 12; i++)
        {
            state = Then(state, new Msg.NewTab(), new Msg.CloseTab());
        }

        Assert.Equal(AppState.MaxClosedTabs, state.ClosedTabs.Length);
        Assert.Equal(new TabId(12), state.ClosedTabs[0].Id);
        Assert.Equal(new TabId(3), state.ClosedTabs[^1].Id);
    }

    [Fact]
    public void Switching_brings_the_parked_panes_back_as_they_were()
    {
        var start = Then(Browsing(), new Msg.ToggleSplit(), new Msg.FocusPane(new PaneId(1)));
        var copied = Then(start, new Msg.NewTab(), new Msg.ToggleSplit());

        var (state, effects) = Step(copied, new Msg.ActivateTab(First));

        Assert.Equal(First, state.ActiveTab);
        Assert.Equal(1, state.FocusedPane);
        Assert.Equal(2, state.Panes.Length);
        var (was, now) = (start.Panes[0].Columns, state.Panes[0].Columns);
        Assert.Equal(was.Length, now.Length);
        for (var i = 0; i < was.Length; i++)
        {
            Assert.Equal((was[i].Location, was[i].CursorName), (now[i].Location, now[i].CursorName));
            Assert.True(was[i].AllEntries == now[i].AllEntries);
        }

        Assert.Equal(new TabId(1), Assert.Single(state.OtherTabs).Id);
        Assert.Equal(2, TestEffects.Of<Effect.LoadPreview>(effects).Count);
    }

    [Fact]
    public void Switching_to_the_current_or_an_unknown_tab_changes_nothing()
    {
        // Owing a jump: a switch that is no switch must not ask for it either.
        var start = ThreeTabs() with { LiveJumps = [new PendingJump(@"C:\a", null)] };

        Msg[] ignored =
        [
            new Msg.ActivateTab(start.ActiveTab), new Msg.ActivateTab(new TabId(9)),
            new Msg.ActivateTabAt(2), new Msg.ActivateTabAt(-1), new Msg.ActivateTabAt(-2), new Msg.ActivateTabAt(3),
            new Msg.CycleTab(0), new Msg.CycleTab(3), new Msg.CycleTab(-3),
            new Msg.MoveTab(new TabId(9), 0), new Msg.MoveTab(start.ActiveTab, 2), new Msg.MoveTab(start.ActiveTab, 99),
            new Msg.CloseTab(new TabId(9)),
        ];
        foreach (var msg in ignored)
        {
            var (state, effects) = Step(start, msg);

            Assert.Same(start, state);
            Assert.Empty(effects);
        }

        var one = Browsing();
        Assert.Same(one, Step(one, new Msg.CycleTab(1)).State);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    [InlineData(4, 0)]
    [InlineData(-4, 1)]
    [InlineData(int.MaxValue, 0)]
    [InlineData(int.MinValue, 0)]
    public void Cycling_wraps_around(int delta, int shown)
    {
        // From the last of three: int.MaxValue leaves 1 when divided by 3, int.MinValue leaves -2.
        var state = Then(ThreeTabs(), new Msg.CycleTab(delta));

        Assert.Equal(shown, state.ActiveTabIndex);
        Assert.Equal(new TabId(shown), state.ActiveTab);
    }

    [Fact]
    public void A_tab_is_reached_by_its_place_and_minus_one_is_the_last()
    {
        var state = Then(ThreeTabs(), new Msg.ActivateTabAt(0));
        Assert.Equal(First, state.ActiveTab);

        Assert.Equal(new TabId(2), Then(state, new Msg.ActivateTabAt(-1)).ActiveTab);
        Assert.Equal(new TabId(1), Then(state, new Msg.ActivateTabAt(1)).ActiveTab);
    }

    [Theory]
    [InlineData(1, 0, 1, 0, 2)] // the live one
    [InlineData(1, 99, 0, 2, 1)]
    [InlineData(0, 2, 1, 2, 0)] // parked, from left of the live one to right of it
    [InlineData(2, -5, 2, 0, 1)]
    [InlineData(0, 1, 1, 0, 2)]
    public void Moving_reorders_the_bar_and_leaves_the_screen_alone(int id, int to, params int[] bar)
    {
        var start = Then(ThreeTabs(), new Msg.ActivateTabAt(1));

        var (state, effects) = Step(start, new Msg.MoveTab(new TabId(id), to));

        Assert.Empty(effects);
        Assert.Equal(bar, BarIds(state));
        Assert.Equal(new TabId(1), state.ActiveTab);
        Assert.True(start.Panes == state.Panes);
    }

    [Fact]
    public void The_tab_bar_is_hidden_and_shown_and_each_time_it_is_remembered()
    {
        var (hidden, hide) = Transition.Apply(Browsing(), new Msg.ToggleTabBar());
        Assert.True(hidden.TabBarHidden);
        Assert.Equal(new Effect.SetTabBarHidden(true), Assert.Single(hide));

        var (shown, show) = Transition.Apply(hidden, new Msg.ToggleTabBar());
        Assert.False(shown.TabBarHidden);
        Assert.Equal(new Effect.SetTabBarHidden(false), Assert.Single(show));
    }

    [Fact]
    public void Leaving_a_tab_closes_its_search_and_rename()
    {
        var two = Then(Browsing(), new Msg.NewTab());

        var searching = Then(two, new Msg.BeginSearch(), new Msg.SearchTextChanged("y"), new Msg.Refresh());
        var (left, effects) = Step(searching, new Msg.CycleTab(1));
        var parked = left.OtherTabs[0].Panes[0];
        Assert.Null(parked.Search);
        Assert.False(parked.NeedsRefresh);
        Assert.DoesNotContain(TestEffects.Of<Effect.ReadDirectory>(effects), r => r.At.Pane == parked.Id);
        Assert.Equal("y.txt", parked.Columns[1].CursorName);

        var renaming = Then(two, new Msg.RenameRequested(two.Focused.FocusedRef), new Msg.EnterSortMode());
        Assert.NotNull(renaming.Rename);
        var renamed = Then(renaming with { InputMode = InputMode.Sort }, new Msg.CycleTab(1));
        Assert.Null(renamed.Rename);
        Assert.Equal(InputMode.Normal, renamed.InputMode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Leaving_a_tab_closes_its_leap_and_shows_every_row_again(bool newTab)
    {
        var leaping = Then(Browsing(), new Msg.NewTab(), new Msg.BeginLeap(), new Msg.LeapTextChanged("y"));
        Assert.Single(leaping.Focused.Columns[1].Entries);
        var id = leaping.Focused.Id;

        var state = Then(leaping, newTab ? new Msg.NewTab() : new Msg.CycleTab(1));

        Pane? parked = null;
        foreach (var tab in state.OtherTabs)
        {
            parked = tab.Panes[0].Id == id ? tab.Panes[0] : parked;
        }

        Assert.NotNull(parked);
        Assert.Null(parked.Leap);
        Assert.Null(parked.Columns[1].Filter);
        Assert.Equal(2, parked.Columns[1].Entries.Length);
        Assert.All(state.Focused.Columns, c => Assert.Null(c.Filter));
    }

    [Fact]
    public void Leaving_a_tab_cancels_a_loading_preview_and_keeps_its_late_result_out()
    {
        var two = Then(Browsing(), new Msg.NewTab());
        var id = two.Focused.Id;
        var generation = two.Focused.Preview.Generation;
        Assert.Equal(PreviewKind.Loading, two.Focused.Preview.Kind);

        var (state, effects) = Step(two, new Msg.CycleTab(1));

        Assert.Equal(new Effect.CancelPreview(id, generation), Assert.Single(TestEffects.Of<Effect.CancelPreview>(effects)));
        var parked = state.OtherTabs[0].Panes[0];
        Assert.Equal(PreviewState.Initial with { Generation = generation + 1 }, parked.Preview);

        var back = Then(state, new Msg.CycleTab(1));
        Assert.True(back.Focused.Preview.Generation > generation);
        Assert.Same(back, Step(back, new Msg.PreviewLoaded(id, generation, PreviewKind.Text, "old", [], null, null)).State);
    }

    [Fact]
    public void A_late_listing_for_a_parked_pane_is_ignored()
    {
        var state = Then(Browsing(), new Msg.NewTab());

        var (after, effects) = Step(
            state, new Msg.DirectoryLoaded(new ColumnRef(new PaneId(0), 1), new Location.RealDirectory(@"C:\a"), []));

        Assert.Same(state, after);
        Assert.Empty(effects);
    }

    [Fact]
    public void Leaving_a_tab_drops_only_a_reveal_aimed_at_its_panes()
    {
        var two = Then(Browsing(), new Msg.NewTab());
        var folder = new Location.RealDirectory(@"C:\a");
        var aimed = two with { RevealTarget = new Reveal("n", two.Focused.FocusedRef, folder) };
        var anywhere = two with { RevealTarget = new Reveal(@"E:\", null, Location.Drives.Instance) };

        Assert.Null(Then(aimed, new Msg.CycleTab(1)).RevealTarget);
        Assert.Equal(anywhere.RevealTarget, Then(anywhere, new Msg.CycleTab(1)).RevealTarget);
    }

    [Fact]
    public void Leaving_a_tab_closes_the_picker_the_address_bar_and_the_report_window()
    {
        var two = Then(Browsing(), new Msg.NewTab());
        two = two.RecordVisit(@"C:\elsewhere");

        var picking = Then(two, new Msg.OpenPicker(PickerKind.History));
        Assert.NotNull(picking.Picker);
        Assert.Null(Then(picking, new Msg.CycleTab(1)).Picker);

        var typing = Then(two, new Msg.BeginAddress());
        Assert.NotNull(typing.Address);
        Assert.Null(Then(typing, new Msg.CycleTab(1)).Address);

        var reporting = Then(
            two,
            new Msg.OperationFinished(
                OperationKind.Copy, new DateTime(2026, 12, 5), [new OperationRecord("a", "b", OperationOutcome.Ok)]),
            new Msg.OpenReports());
        Assert.NotNull(reporting.ReportView);
        var switched = Then(reporting, new Msg.CycleTab(1));
        Assert.Null(switched.ReportView);
        Assert.Equal(reporting.Reports, switched.Reports);
    }

    [Fact]
    public void Jobs_history_and_the_cut_look_carry_on_across_tabs()
    {
        var start = Then(
            Browsing(),
            new Msg.PasteRequested(new ColumnRef(new PaneId(0), 1), [@"D:\f"], IsMove: false),
            new Msg.SetCutPending([@"C:\a\x.txt"]),
            new Msg.NewTab());
        Assert.Single(start.Jobs);

        var state = Then(start, new Msg.CycleTab(1), new Msg.CloseTab());

        Assert.Equal(start.Jobs, state.Jobs);
        Assert.Equal(start.CutPending, state.CutPending);
        Assert.Equal(start.History, state.History);
    }

    [Fact]
    public void Splitting_and_swapping_keep_the_owed_jumps_with_their_panes()
    {
        var owed = new PendingJump(@"D:\owed", null);
        var state = Browsing() with { LiveJumps = [owed] };

        var split = Then(state, new Msg.ToggleSplit());
        Assert.Equal([owed, null], split.LiveJumps);

        var swapped = Then(split, new Msg.SwapPanes());
        Assert.Equal([null, owed], swapped.LiveJumps);

        // Focus stays on top, so closing drops the bottom pane: the one that owes.
        Assert.Equal([null], Then(swapped, new Msg.ToggleSplit()).LiveJumps);

        var copied = Then(split, new Msg.NewTab());
        Assert.Equal([owed, null], copied.LiveJumps);
        Assert.Equal([owed, null], copied.OtherTabs[0].PendingJumps);

        // Jumps travel with their tab.
        var away = Then(copied with { LiveJumps = [] }, new Msg.CycleTab(1));
        Assert.Equal([owed, null], away.LiveJumps);
        Assert.Empty(away.OtherTabs[0].PendingJumps);
    }

    [Fact]
    public void Collapsing_a_section_reaches_the_drive_lists_of_parked_and_closed_tabs()
    {
        var drives = Drives(
            new Entry("h", EntryKind.Header, Group: "g"), new Entry(@"C:\", EntryKind.Drive, Group: "g"));
        var start = AppState.SinglePane([drives]);
        var state = Then(start, new Msg.NewTab(), new Msg.NewTab(), new Msg.CloseTab(new TabId(1)));

        state = Then(state, new Msg.ToggleSection(state.Focused.FocusedRef, 0));

        Assert.Equal(["g"], state.OtherTabs[0].Panes[0].Columns[0].CollapsedGroups);
        Assert.Single(state.OtherTabs[0].Panes[0].Columns[0].Entries);
        Assert.Equal(["g"], state.ClosedTabs[0].Panes[0].Columns[0].CollapsedGroups);

        // A tab closed afterwards is made with the set as it is now.
        var closed = Then(state, new Msg.CloseTab());
        Assert.Equal(["g"], closed.ClosedTabs[0].Panes[0].Columns[0].CollapsedGroups);
    }

    // ---- Arriving ------------------------------------------------------------------------------

    private static readonly PendingJump Owed = new(@"C:\a\b", "z");

    private static Effect.ResolveJump Ask(int pane, PendingJump jump) =>
        new(new PaneId(pane), jump.Folder, BaseDirectory: null, Reveal: jump.CursorName);

    /// <summary>Every live column is loading and asked for once, and nothing else is read.</summary>
    private static void AssertAllReadAgain(AppState state, IReadOnlyList<Effect> effects)
    {
        var reads = TestEffects.Of<Effect.ReadDirectory>(effects);
        var columns = 0;
        foreach (var pane in state.Panes)
        {
            for (var i = 0; i < pane.Columns.Length; i++)
            {
                columns++;
                var column = pane.Columns[i];
                Assert.Equal(LoadState.Loading, column.Load);
                Assert.Contains(new Effect.ReadDirectory(pane.Ref(i), column.Location), reads);
            }
        }

        Assert.Equal(columns, reads.Count);
    }

    /// <summary>Tab 1 on screen, tab 0 parked and owing <paramref name="jumps"/>, one per pane.</summary>
    private static AppState ParkedOwing(AppState start, params PendingJump?[] jumps)
    {
        var two = Then(start, new Msg.NewTab());
        return two with { OtherTabs = [two.OtherTabs[0] with { PendingJumps = [.. jumps] }] };
    }

    /// <summary>A pane showing the whole chain to <c>C:\a</c>, as a jump there leaves it.</summary>
    private static AppState Chained() => AppState.SinglePane(
        [
            Drives(new Entry(@"C:\", EntryKind.Drive)),
            Folder(@"C:\", new Entry("a", EntryKind.Directory)),
            Files(@"C:\a", "x.txt", "y.txt"),
        ],
        2);

    [Theory]
    [InlineData("activate")]
    [InlineData("next")]
    [InlineData("previous")]
    [InlineData("place")]
    [InlineData("close")]
    [InlineData("close by id")]
    public void Arriving_at_a_tab_reads_every_column_again(string route)
    {
        var two = Then(Browsing(), new Msg.NewTab());
        Msg msg = route switch
        {
            "activate" => new Msg.ActivateTab(First),
            "next" => new Msg.CycleTab(1),
            "previous" => new Msg.CycleTab(-1),
            "place" => new Msg.ActivateTabAt(0),
            "close" => new Msg.CloseTab(),
            _ => new Msg.CloseTab(two.ActiveTab),
        };

        var (state, effects) = Step(two, msg);

        Assert.Equal(First, state.ActiveTab);
        AssertAllReadAgain(state, effects);
        Assert.Equal(2, state.Focused.Columns[1].Entries.Length);
        Assert.Empty(TestEffects.Of<Effect.ResolveJump>(effects));
    }

    [Fact]
    public void Arriving_at_a_split_tab_reads_both_panes()
    {
        var two = Then(Browsing(), new Msg.ToggleSplit(), new Msg.NewTab());

        var (state, effects) = Step(two, new Msg.CycleTab(1));

        Assert.Equal(2, state.Panes.Length);
        AssertAllReadAgain(state, effects);
    }

    [Fact]
    public void Arriving_asks_again_for_columns_left_loading_or_failed()
    {
        var failed = new Column(new Location.RealDirectory(@"C:\c"), [], Load: LoadState.Error)
        {
            ErrorMessage = "denied",
        };
        var start = AppState.SinglePane(
            [Files(@"C:\a", "x.txt"), new Column(new Location.RealDirectory(@"C:\b"), []), failed], 0);

        var (state, effects) = Step(Then(start, new Msg.NewTab()), new Msg.CycleTab(1));

        AssertAllReadAgain(state, effects);
    }

    [Fact]
    public void Marks_and_the_cursor_survive_the_listing_that_arrival_asked_for()
    {
        var start = Then(Browsing(), new Msg.ToggleMark(new ColumnRef(new PaneId(0), 1), 1), new Msg.NewTab());
        var back = Then(start, new Msg.CycleTab(1));

        var state = Then(back, new Msg.DirectoryLoaded(
            back.Focused.Ref(1),
            new Location.RealDirectory(@"C:\a"),
            [new Entry("w.txt", EntryKind.File), new Entry("x.txt", EntryKind.File), new Entry("y.txt", EntryKind.File)]));

        var column = state.Focused.Columns[1];
        Assert.Equal("y.txt", column.CursorName);
        Assert.Equal("y.txt", Assert.Single(column.AllEntries, e => e.IsMarked).Name);
    }

    [Fact]
    public void A_new_tab_does_not_read_what_is_already_loaded()
    {
        var (_, effects) = Step(Browsing(), new Msg.NewTab());

        Assert.Empty(TestEffects.Of<Effect.ReadDirectory>(effects));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Arriving_does_not_overwrite_a_cursor_remembered_from_another_tab(bool close)
    {
        var two = Then(Browsing(), new Msg.NewTab());
        var folder = new Location.RealDirectory(@"C:\a");
        var moved = Then(two, new Msg.CursorDown(two.Focused.Ref(1)));
        Assert.Equal("y.txt", moved.RecallCursor(folder));

        var state = Then(moved, close ? new Msg.CloseTab() : new Msg.CycleTab(1));
        Assert.Equal("x.txt", state.Focused.Columns[1].CursorName);
        Assert.Equal("y.txt", state.RecallCursor(folder));

        // Nor does the listing, which leaves the cursor where it was.
        state = Then(state, new Msg.DirectoryLoaded(state.Focused.Ref(1), folder, state.Focused.Columns[1].AllEntries));
        Assert.Equal("y.txt", state.RecallCursor(folder));
    }

    [Fact]
    public void An_owed_jump_is_asked_on_arrival_after_the_reads_and_again_until_it_is_answered()
    {
        var parked = ParkedOwing(Browsing(), Owed);

        var (state, effects) = Step(parked, new Msg.ActivateTab(First));

        Assert.Equal(Ask(0, Owed), Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects)));
        var lastRead = -1;
        var asked = -1;
        for (var i = 0; i < effects.Count; i++)
        {
            lastRead = effects[i] is Effect.ReadDirectory ? i : lastRead;
            asked = effects[i] is Effect.ResolveJump ? i : asked;
        }

        Assert.True(asked > lastRead);
        Assert.Equal([Owed], state.LiveJumps);

        var (_, again) = Step(Then(state, new Msg.CycleTab(1)), new Msg.CycleTab(1));
        Assert.Equal(Ask(0, Owed), Assert.Single(TestEffects.Of<Effect.ResolveJump>(again)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_answer_ends_the_owed_jump(bool failed)
    {
        var state = Then(ParkedOwing(Browsing(), Owed), new Msg.ActivateTab(First));
        var id = state.Focused.Id;

        state = Then(state, failed
            ? new Msg.JumpFailed(id, Owed.Folder, "gone")
            : new Msg.JumpResolved(id, Owed.Folder, Owed.CursorName));

        Assert.Empty(state.LiveJumps);
        var (_, effects) = Step(Then(state, new Msg.CycleTab(1)), new Msg.CycleTab(1));
        Assert.Empty(TestEffects.Of<Effect.ResolveJump>(effects));
    }

    [Theory]
    [InlineData(@"C:\typed")]
    [InlineData(@"c:\A\B")]
    public void A_failure_for_another_path_leaves_the_jump_owed(string path)
    {
        var state = Then(ParkedOwing(Browsing(), Owed), new Msg.ActivateTab(First));

        var (after, _) = Step(state, new Msg.JumpFailed(state.Focused.Id, path, "gone"));

        Assert.Equal("gone", after.Notice);
        Assert.Equal([Owed], after.LiveJumps);
    }

    [Fact]
    public void Answers_for_a_parked_pane_are_ignored_and_the_jump_is_asked_again()
    {
        var away = Then(ParkedOwing(Browsing(), Owed), new Msg.ActivateTab(First), new Msg.CycleTab(1));
        var id = new PaneId(0);

        Assert.Same(away, Step(away, new Msg.JumpResolved(id, Owed.Folder, Owed.CursorName)).State);
        Assert.Same(away, Step(away, new Msg.JumpFailed(id, Owed.Folder, "gone")).State);

        var (_, effects) = Step(away, new Msg.CycleTab(1));
        Assert.Equal(Ask(0, Owed), Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects)));
    }

    [Fact]
    public void A_copy_of_a_tab_that_owes_a_jump_asks_for_itself()
    {
        var start = Browsing() with { LiveJumps = [Owed] };

        var (state, effects) = Step(start, new Msg.NewTab());

        Assert.Equal(Ask(1, Owed), Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects)));
        Assert.Equal([Owed], state.LiveJumps);
        Assert.Equal([Owed], state.OtherTabs[0].PendingJumps);
    }

    [Fact]
    public void In_a_split_tab_only_the_owing_pane_is_asked_and_each_is_ended_on_its_own()
    {
        var split = Then(Browsing(), new Msg.ToggleSplit());
        var (_, one) = Step(ParkedOwing(split, null, Owed), new Msg.ActivateTab(First));
        Assert.Equal(Ask(1, Owed), Assert.Single(TestEffects.Of<Effect.ResolveJump>(one)));

        var other = new PendingJump(@"D:\other", null);
        var (state, both) = Step(ParkedOwing(split, other, Owed), new Msg.ActivateTab(First));
        Assert.Equal(2, TestEffects.Of<Effect.ResolveJump>(both).Count);

        state = Then(state, new Msg.JumpFailed(new PaneId(0), other.Folder, "gone"));
        Assert.Equal([null, Owed], state.LiveJumps);
        Assert.Empty(Then(state, new Msg.JumpFailed(new PaneId(1), Owed.Folder, "gone")).LiveJumps);
    }

    [Fact]
    public void A_closed_tabs_jumps_are_not_asked()
    {
        var other = new PendingJump(@"D:\other", null);
        var two = ParkedOwing(Browsing(), Owed) with { LiveJumps = [other] };

        var (state, effects) = Step(two, new Msg.CloseTab());

        Assert.Equal(Ask(0, Owed), Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects)));
        Assert.Equal([other], Assert.Single(state.ClosedTabs).PendingJumps);

        var (_, parked) = Step(two, new Msg.CloseTab(First));
        Assert.Empty(TestEffects.Of<Effect.ResolveJump>(parked));
    }

    [Fact]
    public void An_answered_jump_lands_the_cursor_once_the_folder_is_listed()
    {
        var state = Then(ParkedOwing(Chained(), Owed), new Msg.ActivateTab(First));
        var id = state.Focused.Id;

        var (jumped, effects) = Step(state, new Msg.JumpResolved(id, Owed.Folder, Owed.CursorName));
        var read = Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects), r => r.At.Index == 3);

        state = Then(jumped, new Msg.DirectoryLoaded(
            read.At, read.Location, [new Entry("y", EntryKind.File), new Entry("z", EntryKind.File)]));

        Assert.Equal(3, state.Focused.FocusedColumn);
        Assert.Equal("z", state.Focused.Columns[3].CursorName);
    }

    [Fact]
    public void An_answered_jump_moves_the_cursor_of_a_column_that_was_kept()
    {
        var owed = new PendingJump(@"C:\a", "y.txt");
        var state = Then(ParkedOwing(Chained(), owed), new Msg.ActivateTab(First));

        var (jumped, effects) = Step(state, new Msg.JumpResolved(state.Focused.Id, owed.Folder, owed.CursorName));

        Assert.Empty(TestEffects.Of<Effect.ReadDirectory>(effects));
        Assert.Equal("y.txt", jumped.Focused.Columns[2].CursorName);

        // The listing asked for on arrival keeps it there.
        state = Then(jumped, new Msg.DirectoryLoaded(
            jumped.Focused.Ref(2), new Location.RealDirectory(owed.Folder), jumped.Focused.Columns[2].AllEntries));
        Assert.Equal("y.txt", state.Focused.Columns[2].CursorName);
    }

    [Theory]
    [InlineData(@"C:\a", 2)] // the column on screen
    [InlineData(@"C:\a\b", 3)] // one the jump opens
    public void A_name_that_is_gone_leaves_the_first_row(string folder, int index)
    {
        var owed = new PendingJump(folder, "gone");
        var state = Then(ParkedOwing(Chained(), owed), new Msg.ActivateTab(First));

        var (jumped, effects) = Step(state, new Msg.JumpResolved(state.Focused.Id, owed.Folder, owed.CursorName));
        var read = Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects), r => r.At.Index == index);
        state = Then(jumped, new Msg.DirectoryLoaded(
            read.At, read.Location, [new Entry("m", EntryKind.File), new Entry("n", EntryKind.File)]));

        var column = state.Focused.Columns[index];
        Assert.Equal((LoadState.Loaded, "m"), (column.Load, column.CursorName));
        Assert.Empty(state.LiveJumps);
    }

    [Fact]
    public void Invariants_see_what_is_wrong_with_tabs()
    {
        var state = Then(Browsing(), new Msg.NewTab());
        var parked = state.OtherTabs[0];
        var pane = parked.Panes[0];
        AppState[] broken =
        [
            state with { ActiveTabIndex = 2 },
            state with { ActiveTab = parked.Id },
            state with { NextTabId = 1 },
            state with { LiveJumps = [null, null] },
            state with { OtherTabs = [parked with { FocusedPane = 1 }] },
            state with { OtherTabs = [parked with { PendingJumps = [null, null] }] },
            state with { OtherTabs = [parked with { Panes = [pane with { Id = state.Focused.Id }] }] },
            state with { OtherTabs = [parked with { Panes = [pane with { NeedsRefresh = true }] }] },
            state with { OtherTabs = [parked with { Panes = [pane with { Preview = state.Focused.Preview }] }] },
            state with { OtherTabs = [parked with { Panes = [pane with { FocusedColumn = 9 }] }] },
        ];

        foreach (var wrong in broken)
        {
            Assert.NotEmpty(wrong.CheckInvariants());
        }
    }
}
