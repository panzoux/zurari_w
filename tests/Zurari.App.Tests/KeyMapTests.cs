using System.Windows.Input;
using Zurari.App;
using Zurari.Core;

namespace Zurari.App.Tests;

/// <summary>
/// What the sort and hidden-file keys mean. The table is pure, so it is checked here in full rather
/// than through a window.
/// </summary>
public class KeyMapTests
{
    [Fact]
    public void S_opens_sort_mode()
    {
        Assert.Equal(new Msg.EnterSortMode(), KeyMap.ResolveNormal(Key.S, ModifierKeys.None, AppState.Initial));
    }

    [Fact]
    public void Ctrl_shift_period_toggles_hidden_files()
    {
        Assert.Equal(
            new Msg.ToggleHiddenFiles(),
            KeyMap.ResolveNormal(Key.OemPeriod, ModifierKeys.Control | ModifierKeys.Shift, AppState.Initial));
    }

    /// <summary>
    /// Plain letters stay unclaimed in normal mode. Incremental search will open on "/", not on a
    /// letter, but nothing is gained by taking letters that mean nothing yet.
    /// </summary>
    [Theory]
    [InlineData(Key.N)]
    [InlineData(Key.E)]
    [InlineData(Key.D)]
    [InlineData(Key.F13)]
    public void Other_letters_mean_nothing_in_normal_mode(Key key)
    {
        Assert.Null(KeyMap.ResolveNormal(key, ModifierKeys.None, AppState.Initial));
    }

    [Fact]
    public void S_with_a_modifier_does_not_open_sort_mode()
    {
        Assert.Null(KeyMap.ResolveNormal(Key.S, ModifierKeys.Control, AppState.Initial));
    }

    [Theory]
    [InlineData(Key.W, ModifierKeys.Control, typeof(Msg.ToggleSplit))]
    [InlineData(Key.O, ModifierKeys.Shift, typeof(Msg.SwapPanes))]
    [InlineData(Key.O, ModifierKeys.None, typeof(Msg.SyncToOtherPane))]
    [InlineData(Key.C, ModifierKeys.None, typeof(Msg.CopyToOtherPane))]
    [InlineData(Key.M, ModifierKeys.None, typeof(Msg.CopyToOtherPane))]
    public void Split_keys_resolve(Key key, ModifierKeys modifiers, Type expected)
    {
        Assert.IsType(expected, KeyMap.ResolveNormal(key, modifiers, AppState.Initial));
    }

    [Fact]
    public void Minus_sends_to_another_window()
    {
        Assert.Equal(new Msg.SendToWindow(), KeyMap.ResolveNormal(Key.OemMinus, ModifierKeys.None, AppState.Initial));
        Assert.Equal(new Msg.SendToWindow(), KeyMap.ResolveNormal(Key.Subtract, ModifierKeys.None, AppState.Initial));
        Assert.Null(KeyMap.ResolveNormal(Key.OemMinus, ModifierKeys.Shift, AppState.Initial));
    }

    [Fact]
    public void M_moves_and_C_copies()
    {
        Assert.Equal(new Msg.CopyToOtherPane(IsMove: true), KeyMap.ResolveNormal(Key.M, ModifierKeys.None, AppState.Initial));
        Assert.Equal(new Msg.CopyToOtherPane(IsMove: false), KeyMap.ResolveNormal(Key.C, ModifierKeys.None, AppState.Initial));
    }

    [Fact]
    public void Tab_focuses_the_other_pane_only_when_split()
    {
        var single = AppState.Initial;
        var (split, _) = Transition.Apply(single, new Msg.ToggleSplit());

        Assert.Null(KeyMap.ResolveNormal(Key.Tab, ModifierKeys.None, single));
        Assert.Equal(new Msg.FocusPane(split.Panes[1].Id), KeyMap.ResolveNormal(Key.Tab, ModifierKeys.None, split));
    }

    [Fact]
    public void Tab_from_the_bottom_pane_goes_back_to_the_top()
    {
        var (split, _) = Transition.Apply(AppState.Initial, new Msg.ToggleSplit());
        var (bottomFocused, _) = Transition.Apply(split, new Msg.FocusPane(split.Panes[1].Id));

        Assert.Equal(
            new Msg.FocusPane(bottomFocused.Panes[0].Id),
            KeyMap.ResolveNormal(Key.Tab, ModifierKeys.None, bottomFocused));
    }

    /// <summary>The clipboard chords are not the split's: Ctrl+C/X/V, Shift+Tab and Ctrl+O stay unmapped here.</summary>
    [Theory]
    [InlineData(Key.C, ModifierKeys.Control)]
    [InlineData(Key.X, ModifierKeys.Control)]
    [InlineData(Key.V, ModifierKeys.Control)]
    [InlineData(Key.O, ModifierKeys.Control)]
    [InlineData(Key.W, ModifierKeys.None)]
    public void Chords_that_look_like_split_keys_are_left_alone(Key key, ModifierKeys modifiers)
    {
        var (split, _) = Transition.Apply(AppState.Initial, new Msg.ToggleSplit());

        Assert.Null(KeyMap.ResolveNormal(key, modifiers, split));
    }

    [Fact]
    public void Shift_Tab_focuses_the_other_pane_only_when_split()
    {
        var single = AppState.Initial;
        var (split, _) = Transition.Apply(single, new Msg.ToggleSplit());

        Assert.Null(KeyMap.ResolveNormal(Key.Tab, ModifierKeys.Shift, single));
        Assert.Equal(new Msg.FocusPane(split.Panes[1].Id), KeyMap.ResolveNormal(Key.Tab, ModifierKeys.Shift, split));
    }

    /// <summary>A guess among the sort letters must never start a job or delete.</summary>
    [Theory]
    [InlineData(Key.C, ModifierKeys.None)]
    [InlineData(Key.Delete, ModifierKeys.None)]
    [InlineData(Key.Delete, ModifierKeys.Shift)]
    [InlineData(Key.V, ModifierKeys.Control)]
    public void In_sort_mode_keys_that_start_a_job_or_delete_close_the_mode_and_do_nothing(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(new KeyMap.SortKeyOutcome.CloseAndSwallow(), KeyMap.ResolveSortMode(key, modifiers));
    }

    [Theory]
    [InlineData(Key.Down, ModifierKeys.None)]
    [InlineData(Key.O, ModifierKeys.None)]
    [InlineData(Key.Tab, ModifierKeys.None)]
    [InlineData(Key.W, ModifierKeys.Control)]
    public void In_sort_mode_other_keys_still_close_and_carry_on(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(new KeyMap.SortKeyOutcome.Close(), KeyMap.ResolveSortMode(key, modifiers));
    }

    [Theory]
    [InlineData(Key.N, SortMode.Name)]
    [InlineData(Key.E, SortMode.Extension)]
    [InlineData(Key.S, SortMode.Size)]
    [InlineData(Key.M, SortMode.Modified)]
    public void A_field_key_chooses_that_field(Key key, SortMode mode)
    {
        Assert.Equal(
            new KeyMap.SortKeyOutcome.Act(new Msg.SetSortMode(mode)),
            KeyMap.ResolveSortMode(key, ModifierKeys.None));
    }

    [Theory]
    [InlineData(Key.N, SortMode.Name)]
    [InlineData(Key.E, SortMode.Extension)]
    [InlineData(Key.S, SortMode.Size)]
    [InlineData(Key.M, SortMode.Modified)]
    public void Shift_with_a_field_key_chooses_it_descending(Key key, SortMode mode)
    {
        Assert.Equal(
            new KeyMap.SortKeyOutcome.Act(new Msg.SetSortDescending(mode)),
            KeyMap.ResolveSortMode(key, ModifierKeys.Shift));
    }

    [Fact]
    public void D_toggles_folders_first()
    {
        Assert.Equal(
            new KeyMap.SortKeyOutcome.Act(new Msg.ToggleDirectoriesFirst()),
            KeyMap.ResolveSortMode(Key.D, ModifierKeys.None));
    }

    [Fact]
    public void Esc_closes_sort_mode()
    {
        Assert.Equal(
            new KeyMap.SortKeyOutcome.Act(new Msg.ExitSortMode()),
            KeyMap.ResolveSortMode(Key.Escape, ModifierKeys.None));
    }

    /// <summary>
    /// Shift is pressed before its letter and arrives as a key of its own. Closing the mode on it
    /// would make Shift+N impossible to type.
    /// </summary>
    [Theory]
    [InlineData(Key.LeftShift)]
    [InlineData(Key.RightShift)]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.RightCtrl)]
    [InlineData(Key.LeftAlt)]
    [InlineData(Key.RightAlt)]
    [InlineData(Key.System)]
    public void A_modifier_on_its_own_waits_for_its_key(Key key)
    {
        Assert.Equal(new KeyMap.SortKeyOutcome.Ignore(), KeyMap.ResolveSortMode(key, ModifierKeys.Shift));
    }

    [Theory]
    [InlineData(Key.Down, ModifierKeys.None)]
    [InlineData(Key.Enter, ModifierKeys.None)]
    [InlineData(Key.OemPeriod, ModifierKeys.Control | ModifierKeys.Shift)]
    public void Any_other_key_closes_the_mode_and_goes_where_it_would_have(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(new KeyMap.SortKeyOutcome.Close(), KeyMap.ResolveSortMode(key, modifiers));
    }

    private static AppState WithTabs(int count)
    {
        var state = AppState.Initial;
        while (state.TabCount < count)
        {
            (state, _) = Transition.Apply(state, new Msg.NewTab());
        }

        return state;
    }

    [Fact]
    public void Ctrl_shift_B_hides_and_shows_the_tab_bar_and_leaves_the_pin_keys_alone()
    {
        var state = AppState.Initial;
        var message = KeyMap.ResolveNormal(Key.B, ModifierKeys.Control | ModifierKeys.Shift, state);

        Assert.Equal(new Msg.ToggleTabBar(), message);
        Assert.False(KeyMap.IsTakenEarly(message!));
        Assert.Null(KeyMap.ResolveNormal(Key.B, ModifierKeys.Control, state));
        Assert.IsType<Msg.PinEntryAtCursor>(KeyMap.ResolveNormal(Key.B, ModifierKeys.Shift, state));
    }

    [Fact]
    public void Ctrl_T_opens_a_tab_and_ctrl_F4_closes_one()
    {
        Assert.Equal(new Msg.NewTab(), KeyMap.ResolveNormal(Key.T, ModifierKeys.Control, AppState.Initial));
        Assert.Equal(new Msg.CloseTab(), KeyMap.ResolveNormal(Key.F4, ModifierKeys.Control, AppState.Initial));
    }

    [Theory]
    [InlineData(Key.Tab, ModifierKeys.Control, 1)]
    [InlineData(Key.PageDown, ModifierKeys.Control, 1)]
    [InlineData(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift, -1)]
    [InlineData(Key.PageUp, ModifierKeys.Control, -1)]
    public void Tabs_are_stepped_through(Key key, ModifierKeys modifiers, int delta)
    {
        Assert.Equal(new Msg.CycleTab(delta), KeyMap.ResolveNormal(key, modifiers, AppState.Initial));
    }

    [Theory]
    [InlineData(Key.D1, 0)]
    [InlineData(Key.D8, 7)]
    [InlineData(Key.D9, -1)]
    [InlineData(Key.NumPad1, 0)]
    [InlineData(Key.NumPad5, 4)]
    [InlineData(Key.NumPad8, 7)]
    [InlineData(Key.NumPad9, -1)]
    public void Ctrl_and_a_digit_shows_the_tab_at_that_place(Key key, int index)
    {
        Assert.Equal(new Msg.ActivateTabAt(index), KeyMap.ResolveNormal(key, ModifierKeys.Control, AppState.Initial));
    }

    [Theory]
    [InlineData(Key.D0, ModifierKeys.Control)]
    [InlineData(Key.D1, ModifierKeys.None)]
    [InlineData(Key.D1, ModifierKeys.Control | ModifierKeys.Alt)]
    [InlineData(Key.T, ModifierKeys.None)]
    [InlineData(Key.F4, ModifierKeys.None)]
    [InlineData(Key.PageDown, ModifierKeys.None)]
    public void Near_misses_of_the_tab_keys_mean_nothing(Key key, ModifierKeys modifiers)
    {
        Assert.Null(KeyMap.ResolveNormal(key, modifiers, AppState.Initial));
    }

    [Fact]
    public void Ctrl_shift_page_keys_move_the_current_tab()
    {
        var state = WithTabs(3);
        const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

        Assert.Equal(new Msg.MoveTab(state.ActiveTab, 1), KeyMap.ResolveNormal(Key.PageUp, CtrlShift, state));
        Assert.Equal(new Msg.MoveTab(state.ActiveTab, 3), KeyMap.ResolveNormal(Key.PageDown, CtrlShift, state));
    }

    [Fact]
    public void Plain_tab_stays_the_panes_with_several_tabs()
    {
        var (split, _) = Transition.Apply(WithTabs(2), new Msg.ToggleSplit());

        Assert.Null(KeyMap.ResolveNormal(Key.Tab, ModifierKeys.None, WithTabs(2)));
        Assert.Equal(new Msg.FocusPane(split.Panes[1].Id), KeyMap.ResolveNormal(Key.Tab, ModifierKeys.None, split));
        Assert.Equal(new Msg.FocusPane(split.Panes[1].Id), KeyMap.ResolveNormal(Key.Tab, ModifierKeys.Shift, split));
    }

    [Fact]
    public void Tab_keys_pane_focus_and_the_task_panel_are_taken_early()
    {
        Msg[] early =
        [
            new Msg.NewTab(), new Msg.CloseTab(), new Msg.CycleTab(1), new Msg.ActivateTabAt(0),
            new Msg.MoveTab(new TabId(0), 1), new Msg.FocusPane(new PaneId(0)), new Msg.ToggleTaskPanel(),
        ];
        foreach (var msg in early)
        {
            Assert.True(KeyMap.IsTakenEarly(msg), msg.ToString());
        }

        Assert.False(KeyMap.IsTakenEarly(new Msg.ToggleSplit()));
        Assert.False(KeyMap.IsTakenEarly(new Msg.EnterSortMode()));
        Assert.False(KeyMap.IsTabCommand(new Msg.FocusPane(new PaneId(0))));
        Assert.False(KeyMap.IsTabCommand(new Msg.ToggleTaskPanel()));
    }

    [Fact]
    public void Only_opening_and_closing_ignore_auto_repeat()
    {
        Assert.True(KeyMap.SwallowsRepeat(new Msg.NewTab()));
        Assert.True(KeyMap.SwallowsRepeat(new Msg.CloseTab()));
        Assert.False(KeyMap.SwallowsRepeat(new Msg.CycleTab(1)));
        Assert.False(KeyMap.SwallowsRepeat(new Msg.ActivateTabAt(0)));
        Assert.False(KeyMap.SwallowsRepeat(new Msg.MoveTab(new TabId(0), 1)));
    }

    [Fact]
    public void Ctrl_T_in_sort_mode_only_closes_it()
    {
        Assert.IsType<KeyMap.SortKeyOutcome.Close>(KeyMap.ResolveSortMode(Key.T, ModifierKeys.Control));
    }
}
