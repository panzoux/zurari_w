using Zurari.App;
using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.App.Tests;

/// <summary>What a tab bar would list (<see cref="StateProjection.ProjectTabs"/>).</summary>
public class TabProjectionTests
{
    private static Column Listing(string path) => new(
        new Location.RealDirectory(path), [new Entry("a.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded);

    private static Column Virtual(Location location) => new(location, [], Load: LoadState.Loaded);

    private static AppState Then(AppState state, Msg msg)
    {
        var (next, _) = Transition.Apply(state, msg);
        return next;
    }

    private static StateProjection.TabVm Only(Column column) =>
        Assert.Single(StateProjection.ProjectTabs(AppState.SinglePane([column])));

    [Fact]
    public void A_tab_is_named_by_the_focused_columns_folder_with_the_path_as_its_tooltip()
    {
        var tab = Only(Listing(@"C:\work\docs"));

        Assert.Equal(new StateProjection.TabVm(new TabId(0), "docs", string.Empty, @"C:\work\docs", IsActive: true, IsSplit: false), tab);
    }

    [Fact]
    public void A_drive_root_the_drive_list_and_the_recycle_bin_have_their_own_names()
    {
        Assert.Equal("C:", Only(Listing(@"C:\")).Label);
        Assert.Equal("PC", Only(Virtual(Location.Drives.Instance)).Label);
        Assert.Equal("PC", Only(Virtual(Location.Drives.Instance)).Tooltip);
        Assert.Equal("ゴミ箱", Only(Virtual(Location.RecycleBin.Instance)).Label);
    }

    [Fact]
    public void A_split_tab_names_the_focused_pane_first_and_lists_paths_top_to_bottom()
    {
        var state = TwoPanes(Listing(@"C:\up"), Listing(@"C:\down"), focused: 1);

        var tab = Assert.Single(StateProjection.ProjectTabs(state));

        Assert.True(tab.IsSplit);
        Assert.Equal("down", tab.Main);
        Assert.Equal("up", tab.Rest);
        Assert.Equal("down | up", tab.Label);
        Assert.Equal("▲ C:\\up\n▼ C:\\down", tab.Tooltip);
    }

    [Fact]
    public void Tabs_are_listed_in_bar_order_with_the_live_one_marked()
    {
        var first = AppState.SinglePane([Listing(@"C:\one")]);
        var second = Then(first, new Msg.NewTab());
        var third = Then(second, new Msg.NewTab());
        var middle = Then(third, new Msg.ActivateTabAt(1));

        var tabs = StateProjection.ProjectTabs(middle);

        Assert.Equal(3, tabs.Count);
        Assert.Equal(new TabId(0), tabs[0].TabId);
        Assert.Equal(new TabId(1), tabs[1].TabId);
        Assert.Equal(new TabId(2), tabs[2].TabId);
        Assert.False(tabs[0].IsActive);
        Assert.True(tabs[1].IsActive);
        Assert.False(tabs[2].IsActive);
    }

    [Fact]
    public void A_pane_owed_a_jump_is_named_by_where_it_is_going()
    {
        var drives = Virtual(Location.Drives.Instance);
        var state = AppState.SinglePane([drives]) with
        {
            LiveJumps = [new PendingJump(@"D:\music\live", CursorName: null)],
        };
        var parked = state with
        {
            OtherTabs =
            [
                new Workspace(new TabId(1), [new Pane(new PaneId(1), [drives], 0)], 0)
                {
                    PendingJumps = [new PendingJump(@"E:\", CursorName: null)],
                },
            ],
            NextTabId = 2,
            NextPaneId = 2,
        };

        var tabs = StateProjection.ProjectTabs(parked);

        Assert.Equal("live", tabs[0].Label);
        Assert.Equal(@"D:\music\live", tabs[0].Tooltip);
        Assert.Equal("E:", tabs[1].Label);
        Assert.Equal(@"E:\", tabs[1].Tooltip);
    }
}
