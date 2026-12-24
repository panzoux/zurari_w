using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Zurari.Core;

namespace Zurari.Core.Tests;

/// <summary>The tab list (7f.5) on the list picker, and the other tabs as copy destinations.</summary>
/// <remarks>Paths are only ever split by Core's own code here, so the tests read the same on any OS.</remarks>
public class TabListTests
{
    private static Column Files(string path) => new(
        new Location.RealDirectory(path),
        [new Entry("x.txt", EntryKind.File)],
        Cursor: 0,
        Load: LoadState.Loaded);

    private static Column Drives(params Entry[] entries) => new(
        Location.Drives.Instance, [.. entries], Cursor: entries.Length > 0 ? 0 : -1, Load: LoadState.Loaded);

    private static Workspace Tab(int id, params Column[] panes)
    {
        var built = ImmutableArray.CreateBuilder<Pane>(panes.Length);
        for (var p = 0; p < panes.Length; p++)
        {
            built.Add(new Pane(new PaneId((id * 2) + p), [panes[p]], 0));
        }

        return new Workspace(new TabId(id), built.MoveToImmutable(), 0);
    }

    private static AppState Window(int active, params Workspace[] tabs)
    {
        var others = ImmutableArray.CreateBuilder<Workspace>();
        for (var i = 0; i < tabs.Length; i++)
        {
            if (i != active)
            {
                others.Add(tabs[i]);
            }
        }

        var live = tabs[active];
        return AppState.SinglePane([Drives()], 0) with
        {
            Panes = live.Panes,
            FocusedPane = live.FocusedPane,
            LiveJumps = live.PendingJumps,
            ActiveTab = live.Id,
            ActiveTabIndex = active,
            OtherTabs = others.ToImmutable(),
            NextPaneId = 100,
            NextTabId = 100,
        };
    }

    /// <summary>Tabs 0 (docs), 1 (split down | up, bottom focused) and 2 (music), <paramref name="active"/> on screen.</summary>
    private static AppState Three(int active) => Window(
        active,
        Tab(0, Files(@"C:\home\docs")),
        Tab(1, Files(@"C:\up"), Files(@"C:\down")) with { FocusedPane = 1 },
        Tab(2, Files(@"D:\music")));

    private static (AppState State, IReadOnlyList<Effect> Effects) Step(AppState state, Msg msg)
    {
        var result = Transition.Apply(state, msg);
        Assert.Empty(result.State.CheckInvariants());
        return result;
    }

    private static AppState Then(AppState state, params Msg[] msgs)
    {
        Assert.Empty(state.CheckInvariants());
        foreach (var msg in msgs)
        {
            state = Step(state, msg).State;
        }

        return state;
    }

    private static AppState Listing(AppState state) => Then(state, new Msg.OpenPicker(PickerKind.Tabs));

    private static string[] Labels(AppState state)
    {
        var picker = state.Picker!;
        var labels = new string[picker.Visible.Length];
        for (var v = 0; v < labels.Length; v++)
        {
            labels[v] = picker.Items[picker.Visible[v]].Label;
        }

        return labels;
    }

    [Fact]
    public void The_list_holds_every_tab_in_bar_order_with_the_one_on_screen_highlighted()
    {
        var state = Listing(Three(1));

        var picker = state.Picker!;
        Assert.Equal(PickerKind.Tabs, picker.Kind);
        Assert.Equal(state.Focused.Id, picker.Pane);
        Assert.Equal(["1  docs", "2  down | up", "3  music"], Labels(state));
        Assert.Equal(@"C:\home\docs", picker.Items[0].Path);
        Assert.Equal(@"▲ C:\up  ▼ C:\down", picker.Items[1].Path);
        Assert.Equal(new TabId(2), picker.Items[2].Tab);
        Assert.Equal(1, picker.Cursor);
    }

    [Fact]
    public void One_tab_is_listed_and_drives_the_bin_and_an_owed_jump_are_named_as_on_the_bar()
    {
        Assert.Equal(["1  PC"], Labels(Listing(Window(0, Tab(0, Drives())))));

        var bin = new Column(Location.RecycleBin.Instance, [], Load: LoadState.Loaded);
        var state = Listing(Window(
            0,
            Tab(0, bin),
            Tab(1, Drives()) with { PendingJumps = [new PendingJump(@"E:\owed", null)] }));

        Assert.Equal(["1  ゴミ箱", "2  owed"], Labels(state));
        Assert.Equal(@"E:\owed", state.Picker!.Items[1].Path);
    }

    [Theory]
    [InlineData("music", "3  music")]
    [InlineData("home", "1  docs")]
    [InlineData("up down", "2  down | up")]
    [InlineData("3", "3  music")]
    public void Typing_filters_by_name_path_or_number(string text, string expected)
    {
        var state = Then(Listing(Three(0)), new Msg.PickerTextChanged(text));

        Assert.Equal([expected], Labels(state));
        Assert.Equal(0, state.Picker!.Cursor);
    }

    [Fact]
    public void A_migemo_pattern_filters_the_tabs_too()
    {
        var state = Then(
            Listing(Window(0, Tab(0, Files(@"C:\a")), Tab(1, Files(@"C:\日本")))),
            new Msg.PickerTextChanged("nihon"),
            new Msg.MigemoExpanded("nihon", new Regex("日本", NameQuery.PatternOptions)));

        Assert.Equal(["2  日本"], Labels(state));
    }

    [Fact]
    public void Enter_closes_the_list_and_arrives_at_the_tab()
    {
        var listing = Then(Listing(Three(0)), new Msg.PickerStep(2));

        var (state, effects) = Step(listing, new Msg.PickerConfirm());

        Assert.Null(state.Picker);
        Assert.Equal(new TabId(2), state.ActiveTab);
        Assert.Equal(2, state.ActiveTabIndex);
        Assert.Equal(LoadState.Loading, state.Focused.Columns[0].Load);
        Assert.Equal(state.Focused.Ref(0), Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects)).At);
    }

    [Fact]
    public void Enter_on_the_tab_on_screen_or_on_one_that_has_gone_only_closes_the_list()
    {
        var listing = Listing(Three(0));
        var (same, effects) = Step(listing, new Msg.PickerConfirm());
        Assert.Equal(listing with { Picker = null }, same);
        Assert.Empty(effects);

        // Closed from elsewhere while the list still shows it.
        var stale = Then(listing, new Msg.PickerStep(2), new Msg.CloseTab(new TabId(2)));
        var (closed, none) = Step(stale, new Msg.PickerConfirm());
        Assert.Null(closed.Picker);
        Assert.Equal(new TabId(0), closed.ActiveTab);
        Assert.Empty(none);
    }

    [Fact]
    public void Delete_on_a_parked_tab_closes_it_and_renumbers_the_list_which_stays_open()
    {
        var listing = Then(Listing(Three(0)), new Msg.PickerStep(1));

        var (state, effects) = Step(listing, new Msg.PickerCloseTab());

        Assert.Equal(2, state.TabCount);
        Assert.Equal(new TabId(1), state.ClosedTabs[0].Id);
        Assert.Equal(["1  docs", "2  music"], Labels(state));
        Assert.Equal(1, state.Picker!.Cursor);
        Assert.Equal(listing.Picker!.Pane, state.Picker.Pane);
        Assert.Empty(effects);
    }

    [Fact]
    public void Delete_on_the_tab_on_screen_shows_its_neighbour_and_moves_the_list_to_the_new_pane()
    {
        var (state, effects) = Step(Listing(Three(1)), new Msg.PickerCloseTab());

        Assert.Equal(new TabId(2), state.ActiveTab);
        Assert.NotNull(state.Picker);
        Assert.Equal(state.Focused.Id, state.Picker.Pane);
        Assert.Equal(["1  docs", "2  music"], Labels(state));
        Assert.Equal(1, state.Picker.Cursor);
        Assert.NotEmpty(TestEffects.Of<Effect.ReadDirectory>(effects));

        // And again, at the right end: the highlight goes to the row that is now last.
        state = Then(state, new Msg.PickerCloseTab());
        Assert.Equal(new TabId(0), state.ActiveTab);
        Assert.Equal(["1  docs"], Labels(state));
        Assert.Equal(0, state.Picker!.Cursor);
    }

    [Fact]
    public void Delete_on_the_last_tab_is_a_notice_and_the_list_stays()
    {
        var listing = Listing(Window(0, Tab(0, Files(@"C:\a"))));

        var (state, effects) = Step(listing, new Msg.PickerCloseTab());

        Assert.Equal("最後のタブは閉じられません", state.Notice);
        Assert.Equal(1, state.TabCount);
        Assert.Equal(["1  a"], Labels(state));
        Assert.Equal(0, state.Picker!.Cursor);
        Assert.Empty(effects);
    }

    [Fact]
    public void Delete_keeps_the_filter_and_an_emptied_list_stays_open()
    {
        var state = Then(
            Listing(Window(0, Tab(0, Files(@"C:\keep")), Tab(1, Files(@"C:\log1")), Tab(2, Files(@"C:\log2")))),
            new Msg.PickerTextChanged("log"),
            new Msg.PickerStep(1),
            new Msg.PickerCloseTab());

        Assert.Equal("log", state.Picker!.Query.Text);
        Assert.Equal(["2  log1"], Labels(state));
        Assert.Equal(0, state.Picker.Cursor);

        state = Then(state, new Msg.PickerCloseTab());
        Assert.NotNull(state.Picker);
        Assert.Empty(state.Picker.Visible);
        Assert.Equal(-1, state.Picker.Cursor);
        Assert.Single(state.Picker.Items);

        // Nothing highlighted: neither key does anything.
        Assert.Same(state, Step(state, new Msg.PickerCloseTab()).State);
        Assert.Same(state, Step(state, new Msg.PickerConfirm()).State);
    }

    [Fact]
    public void Delete_does_nothing_in_another_list_or_with_none()
    {
        var state = Then(Three(0) with { History = [@"C:\h"] }, new Msg.OpenPicker(PickerKind.History));

        Assert.Same(state, Step(state, new Msg.PickerCloseTab()).State);
        var closed = Three(0);
        Assert.Same(closed, Step(closed, new Msg.PickerCloseTab()).State);
    }

    [Fact]
    public void Switching_tabs_by_any_other_way_closes_the_list()
    {
        Assert.Null(Then(Listing(Three(0)), new Msg.CycleTab(1)).Picker);
        Assert.Null(Then(Listing(Three(0)), new Msg.NewTab()).Picker);
    }

    [Fact]
    public void A_destination_offers_the_other_tabs_folders_before_pins_and_history()
    {
        var pin = new Entry(
            @"C:\pin", EntryKind.Directory, Group: EntryGroups.Pinned,
            Target: new Location.RealDirectory(@"C:\pin"), DisplayName: "ピン先");
        var live = new Workspace(
            new TabId(0),
            [new Pane(new PaneId(0), [Drives(pin), Files(@"C:\work")], 1)],
            0);
        var state = Window(
            0,
            live,
            Tab(1, Files(@"D:\pics")),
            Tab(2, Files(@"E:\top"), Files(@"E:\bottom")) with { FocusedPane = 1 },
            Tab(3, Drives()),
            Tab(4, Files(@"c:\WORK")),
            Tab(5, Drives()) with { PendingJumps = [new PendingJump(@"F:\owed", null)] },
            Tab(6, Files(@"C:\pin"), Files(@"D:\PICS"))) with
        {
            History = [@"E:\top", @"G:\old"],
        };

        var picker = Then(state, new Msg.CopyToOtherPane(IsMove: false)).Picker!;

        var rows = new string[picker.Items.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = picker.Items[i].Label + " = " + picker.Items[i].Path;
        }

        Assert.Equal(
            [
                @"タブ: pics = D:\pics",
                @"タブ: bottom = E:\bottom",
                @"タブ: top = E:\top",
                @"タブ: owed = F:\owed",
                @"タブ: pin = C:\pin",
                @"G:\old = G:\old",
            ],
            rows);
    }

    [Fact]
    public void Another_tab_is_enough_to_open_the_destination_list_and_confirming_it_starts_the_job()
    {
        var state = Then(
            Window(0, Tab(0, Files(@"C:\work")), Tab(1, Files(@"D:\pics"))),
            new Msg.CopyToOtherPane(IsMove: true));

        var (confirmed, effects) = Step(state, new Msg.PickerConfirm());

        Assert.Null(confirmed.Picker);
        var job = Assert.Single(TestEffects.Of<Effect.RunFileJob>(effects));
        Assert.Equal(@"D:\pics", job.DestDir);
        Assert.Equal(JobKind.Move, job.Kind);
        Assert.Equal(new TabId(0), confirmed.ActiveTab);
    }
}
