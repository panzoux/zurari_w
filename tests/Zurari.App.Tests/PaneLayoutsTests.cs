using Zurari.App;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App.Tests;

/// <summary>
/// Which pane's scroll position and widths each row is given (<see cref="PaneLayouts"/>), and
/// which pointer gestures still belong to a row's pane (<see cref="RowPresses"/>).
/// </summary>
public class PaneLayoutsTests
{
    /// <summary>Two stand-in rows: what each would report, and what each was told to show.</summary>
    private sealed class Rows
    {
        private readonly PaneLayouts layouts = new(rowCount: 2);

        public ColumnBrowserLayout[] Current { get; } = [ColumnBrowserLayout.Default, ColumnBrowserLayout.Default];

        public int Shows { get; private set; }

        public AppState State { get; private set; } = AppState.SinglePane(
            [new Column(new Location.RealDirectory(@"C:\a"), [], Load: LoadState.Loaded)]);

        public Rows() => Follow();

        public void Send(Msg msg)
        {
            (State, _) = Transition.Apply(State, msg);
            Follow();
        }

        /// <summary>The user scrolls <paramref name="row"/>.</summary>
        public void Scroll(int row, double offset) => Current[row] = new(offset, [offset + 240]);

        private void Follow() => layouts.Follow(
            State,
            row => Current[row],
            (row, layout) =>
            {
                Current[row] = layout;
                Shows++;
            });
    }

    [Fact]
    public void A_new_tab_starts_as_the_original_was_scrolled_and_each_keeps_its_own()
    {
        var rows = new Rows();
        rows.Scroll(0, 10);

        rows.Send(new Msg.NewTab());
        Assert.Equal(10, rows.Current[0].HorizontalOffset);
        Assert.Equal(250, rows.Current[0].Widths[0]);

        rows.Scroll(0, 20);
        rows.Send(new Msg.CycleTab(-1));
        Assert.Equal(10, rows.Current[0].HorizontalOffset);

        rows.Send(new Msg.CycleTab(1));
        Assert.Equal(20, rows.Current[0].HorizontalOffset);
    }

    [Fact]
    public void A_state_that_keeps_every_row_on_its_pane_shows_nothing()
    {
        var rows = new Rows();
        var shows = rows.Shows;

        rows.Send(new Msg.EnterSortMode());

        Assert.Equal(shows, rows.Shows);
    }

    [Fact]
    public void A_swap_takes_each_layout_along_with_its_pane()
    {
        var rows = new Rows();
        rows.Send(new Msg.ToggleSplit());
        rows.Scroll(0, 10);
        rows.Scroll(1, 20);

        rows.Send(new Msg.SwapPanes());

        Assert.Equal(20, rows.Current[0].HorizontalOffset);
        Assert.Equal(10, rows.Current[1].HorizontalOffset);
    }

    [Fact]
    public void Closing_the_split_from_the_bottom_brings_that_panes_layout_to_the_top()
    {
        var rows = new Rows();
        rows.Send(new Msg.ToggleSplit());
        rows.Scroll(0, 10);
        rows.Scroll(1, 20);
        rows.Send(new Msg.FocusPane(rows.State.Panes[1].Id));

        rows.Send(new Msg.ToggleSplit());

        Assert.Equal(20, rows.Current[0].HorizontalOffset);
    }

    [Fact]
    public void A_pane_opened_by_the_split_starts_with_the_default_layout()
    {
        var rows = new Rows();
        rows.Scroll(1, 99);

        rows.Send(new Msg.ToggleSplit());

        Assert.Same(ColumnBrowserLayout.Default, rows.Current[1]);
    }

    [Fact]
    public void Coming_back_to_a_split_tab_restores_both_rows()
    {
        var rows = new Rows();
        rows.Send(new Msg.ToggleSplit());
        rows.Scroll(0, 10);
        rows.Scroll(1, 20);
        rows.Send(new Msg.NewTab());
        Assert.Equal(10, rows.Current[0].HorizontalOffset);
        Assert.Equal(20, rows.Current[1].HorizontalOffset);
        rows.Send(new Msg.ToggleSplit());

        rows.Send(new Msg.CycleTab(-1));

        Assert.Equal(10, rows.Current[0].HorizontalOffset);
        Assert.Equal(20, rows.Current[1].HorizontalOffset);
    }

    [Fact]
    public void Closing_a_tab_shows_the_neighbours_layout()
    {
        var rows = new Rows();
        rows.Scroll(0, 10);
        rows.Send(new Msg.NewTab());
        rows.Scroll(0, 20);

        rows.Send(new Msg.CloseTab());

        Assert.Equal(10, rows.Current[0].HorizontalOffset);
    }

    [Fact]
    public void A_gesture_applies_only_to_the_pane_it_started_on()
    {
        var presses = new RowPresses(rowCount: 2);
        var first = new PaneId(0);
        var other = new PaneId(3);

        Assert.True(presses.StillApplies(0, first));
        Assert.False(presses.StillApplies(1, null));

        presses.Press(0, first);
        Assert.True(presses.StillApplies(0, first));
        Assert.False(presses.StillApplies(0, other));
        Assert.False(presses.StillApplies(0, null));
        Assert.True(presses.StillApplies(1, other));
    }
}
