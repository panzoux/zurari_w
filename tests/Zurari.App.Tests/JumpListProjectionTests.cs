using System.Windows.Input;
using Zurari.App;
using Zurari.Core;

namespace Zurari.App.Tests;

/// <summary>The 7c keys, the address bar and the picker as the window draws them.</summary>
public class JumpListProjectionTests
{
    private static AppState Browsing() => AppState.SinglePane(
        [
            new Column(
                Location.Drives.Instance,
                [
                    new Entry(
                        @"C:\Users\u\Downloads", EntryKind.Directory, Group: EntryGroups.Favorites,
                        Target: new Location.RealDirectory(@"C:\Users\u\Downloads"), DisplayName: "ダウンロード"),
                    new Entry(@"C:\", EntryKind.Drive, Group: EntryGroups.Drives),
                ],
                Cursor: 1,
                Load: LoadState.Loaded),
            new Column(
                new Location.RealDirectory(@"C:\"), [new Entry("a.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded),
        ],
        focusedColumn: 1) with
    {
        History = [@"C:\", @"D:\photos"],
    };

    private static AppState Apply(AppState state, params Msg[] msgs)
    {
        foreach (var msg in msgs)
        {
            state = Transition.Apply(state, msg).State;
        }

        return state;
    }

    [Fact]
    public void Shift_K_makes_a_folder_at_the_cursor_and_the_status_bar_says_so()
    {
        var state = Browsing();
        Assert.Equal(new Msg.CreateFolderAtCursor(state.Focused.FocusedRef), KeyMap.ResolveNormal(Key.K, ModifierKeys.Shift, state));
        Assert.Contains("Shift+K フォルダー作成", StateProjection.ProjectStatusBar(state).Hints);

        // Guessed among the sort letters, it only closes the mode.
        Assert.Equal(new KeyMap.SortKeyOutcome.CloseAndSwallow(), KeyMap.ResolveSortMode(Key.K, ModifierKeys.Shift));
    }

    [Fact]
    public void Each_pane_has_its_own_path_and_the_top_panes_is_edited_on_top()
    {
        var one = Browsing();
        Assert.Equal(@"C:\a.txt", StateProjection.ProjectStatusBar(one).Path);
        Assert.Null(StateProjection.ProjectStatusBar(one).TopPath);
        Assert.False(StateProjection.ProjectModeBar(Apply(one, new Msg.BeginPathEdit(one.Focused.Id))).OnTop);

        // The bottom pane on the drive list; the paths stay put whichever pane has the focus.
        var split = Apply(one, new Msg.ToggleSplit());
        var bottom = split.Panes[1];
        split = Apply(split, new Msg.FocusPane(bottom.Id), new Msg.FocusColumn(bottom.Ref(0)));
        foreach (var pane in split.Panes)
        {
            var bar = StateProjection.ProjectStatusBar(Apply(split, new Msg.FocusPane(pane.Id)));
            Assert.Equal(@"C:\a.txt", bar.TopPath);
            Assert.Equal(@"C:\", bar.Path);
        }

        Assert.True(StateProjection.ProjectModeBar(Apply(split, new Msg.BeginPathEdit(split.Panes[0].Id))).OnTop);
        Assert.False(StateProjection.ProjectModeBar(Apply(split, new Msg.BeginPathEdit(bottom.Id))).OnTop);
    }

    [Fact]
    public void B_h_shift_B_and_ctrl_L_are_the_jump_keys()
    {
        var state = Browsing();
        Assert.Equal(new Msg.OpenPicker(PickerKind.Bookmarks), KeyMap.ResolveNormal(Key.B, ModifierKeys.None, state));
        Assert.Equal(new Msg.OpenPicker(PickerKind.History), KeyMap.ResolveNormal(Key.H, ModifierKeys.None, state));
        Assert.Equal(new Msg.PinEntryAtCursor(state.Focused.FocusedRef), KeyMap.ResolveNormal(Key.B, ModifierKeys.Shift, state));
        Assert.Equal(new Msg.BeginAddress(), KeyMap.ResolveNormal(Key.L, ModifierKeys.Control, state));
    }

    [Theory]
    [InlineData(Key.Up, ModifierKeys.None, -1)]
    [InlineData(Key.P, ModifierKeys.Control, -1)]
    [InlineData(Key.Down, ModifierKeys.None, 1)]
    [InlineData(Key.N, ModifierKeys.Control, 1)]
    [InlineData(Key.PageDown, ModifierKeys.None, 10)]
    public void The_picker_owns_the_movement_keys(Key key, ModifierKeys modifiers, int delta)
    {
        Assert.Equal(new Msg.PickerStep(delta), KeyMap.ResolvePickerKey(key, modifiers, PickerKind.Bookmarks));
    }

    [Fact]
    public void The_picker_and_address_bar_confirm_on_enter_and_cancel_on_esc_and_leave_letters_to_the_box()
    {
        Assert.Equal(new Msg.PickerConfirm(), KeyMap.ResolvePickerKey(Key.Enter, ModifierKeys.None, PickerKind.Bookmarks));
        Assert.Equal(new Msg.PickerCancel(), KeyMap.ResolvePickerKey(Key.Escape, ModifierKeys.None, PickerKind.Bookmarks));
        Assert.Null(KeyMap.ResolvePickerKey(Key.A, ModifierKeys.None, PickerKind.Bookmarks));
        Assert.Equal(new Msg.EndAddress(Submit: true), KeyMap.ResolveAddressKey(Key.Enter, ModifierKeys.None));
        Assert.Equal(new Msg.EndAddress(Submit: false), KeyMap.ResolveAddressKey(Key.Escape, ModifierKeys.None));
        Assert.Null(KeyMap.ResolveAddressKey(Key.Back, ModifierKeys.None));
    }

    [Fact]
    public void The_address_bar_takes_the_path_bars_place()
    {
        var bar = StateProjection.ProjectModeBar(Apply(Browsing(), new Msg.BeginAddress()));

        Assert.Equal(StateProjection.ModeBarKind.Address, bar.Kind);
        Assert.Equal("アドレス", bar.Prefix);
        Assert.Equal(@"C:\", bar.Text);
    }

    [Fact]
    public void The_pin_picker_shows_labels_with_their_paths_and_a_count()
    {
        var vm = StateProjection.ProjectPicker(Apply(Browsing(), new Msg.OpenPicker(PickerKind.Bookmarks)));

        Assert.NotNull(vm);
        Assert.Equal("ピン", vm.Title);
        var row = Assert.Single(vm.Rows);
        Assert.Equal("ダウンロード", row.Label);
        Assert.Equal(@"C:\Users\u\Downloads", row.Detail);
        Assert.Equal(0, vm.Selected);
        Assert.Equal("1 / 1", vm.Count);
    }

    [Fact]
    public void The_destination_picker_names_the_job_and_marks_history_rows()
    {
        var vm = StateProjection.ProjectPicker(Apply(Browsing(), new Msg.CopyToOtherPane(IsMove: true)));

        Assert.NotNull(vm);
        Assert.Equal("移動先 (1 件)", vm.Title);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal(@"D:\photos", vm.Rows[1].Label);
        Assert.Equal("履歴", vm.Rows[1].Detail);
    }

    [Fact]
    public void Hints_mention_the_jump_keys_and_change_while_a_picker_is_open()
    {
        Assert.Contains("b ピン  h 履歴  Ctrl+L アドレス", StateProjection.ProjectStatusBar(Browsing()).Hints);

        var picking = Apply(Browsing(), new Msg.CopyToOtherPane(IsMove: false));
        Assert.StartsWith("↑↓ 選択  Enter コピー", StateProjection.ProjectStatusBar(picking).Hints);

        Assert.Null(StateProjection.ProjectPicker(Browsing()));
    }
}
