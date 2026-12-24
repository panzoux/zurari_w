using System.Windows.Input;
using Zurari.App;
using Zurari.Core;

namespace Zurari.App.Tests;

/// <summary>The tab list's keys and the picker as the window draws it (7f.5).</summary>
public class TabListProjectionTests
{
    private static AppState Browsing() => AppState.SinglePane(
        [
            new Column(
                new Location.RealDirectory(@"C:\docs"), [new Entry("a.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded),
        ],
        focusedColumn: 0);

    private static AppState Apply(AppState state, params Msg[] msgs)
    {
        foreach (var msg in msgs)
        {
            state = Transition.Apply(state, msg).State;
        }

        return state;
    }

    [Fact]
    public void Ctrl_Shift_T_opens_the_list_as_a_tab_key_and_a_held_key_opens_it_once()
    {
        const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

        var msg = KeyMap.ResolveNormal(Key.T, CtrlShift, Browsing());

        Assert.Equal(new Msg.OpenPicker(PickerKind.Tabs), msg);
        Assert.True(KeyMap.IsTabCommand(msg!));
        Assert.True(KeyMap.IsTakenEarly(msg!));
        Assert.True(KeyMap.SwallowsRepeat(msg!));
        Assert.False(KeyMap.IsTabCommand(new Msg.OpenPicker(PickerKind.History)));
        Assert.False(KeyMap.SwallowsRepeat(new Msg.OpenPicker(PickerKind.History)));
    }

    [Fact]
    public void Delete_and_Ctrl_Shift_T_are_the_tab_lists_own_keys()
    {
        const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

        Assert.Equal(new Msg.PickerCloseTab(), KeyMap.ResolvePickerKey(Key.Delete, ModifierKeys.None, PickerKind.Tabs));
        Assert.Equal(new Msg.PickerCancel(), KeyMap.ResolvePickerKey(Key.T, CtrlShift, PickerKind.Tabs));
        Assert.Null(KeyMap.ResolvePickerKey(Key.Delete, ModifierKeys.Shift, PickerKind.Tabs));
        Assert.Null(KeyMap.ResolvePickerKey(Key.T, ModifierKeys.Control, PickerKind.Tabs));
        foreach (var kind in (ReadOnlySpan<PickerKind>)[PickerKind.Bookmarks, PickerKind.History, PickerKind.Destination])
        {
            Assert.Null(KeyMap.ResolvePickerKey(Key.Delete, ModifierKeys.None, kind));
            Assert.Null(KeyMap.ResolvePickerKey(Key.T, CtrlShift, kind));
        }

        Assert.True(KeyMap.SwallowsPickerRepeat(Key.Delete, new Msg.PickerCloseTab()));
        Assert.True(KeyMap.SwallowsPickerRepeat(Key.T, new Msg.PickerCancel()));
        Assert.False(KeyMap.SwallowsPickerRepeat(Key.Escape, new Msg.PickerCancel()));
        Assert.False(KeyMap.SwallowsPickerRepeat(Key.Down, new Msg.PickerStep(1)));
    }

    [Fact]
    public void The_list_is_titled_and_shows_each_tabs_full_path_with_its_own_hints()
    {
        var state = Apply(Browsing(), new Msg.ToggleSplit(), new Msg.NewTab(), new Msg.OpenPicker(PickerKind.Tabs));

        var vm = StateProjection.ProjectPicker(state);

        Assert.NotNull(vm);
        Assert.Equal("タブ", vm.Title);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal(1, vm.Selected);
        Assert.False(vm.Rows[0].IsCurrent);
        Assert.True(vm.Rows[1].IsCurrent);
        Assert.Equal("2 / 2", vm.Count);
        var tabs = StateProjection.ProjectTabs(state);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal($"{i + 1}  {tabs[i].Label}", vm.Rows[i].Label);
            Assert.Equal(tabs[i].Tooltip.Replace("\n", "  ", StringComparison.Ordinal), vm.Rows[i].Detail);
        }

        Assert.Equal(
            "↑↓ 選択  Enter 切り替え  Delete タブを閉じる  Esc 閉じる  (文字で絞り込み)",
            StateProjection.ProjectStatusBar(state).Hints);
    }

    [Fact]
    public void Another_tabs_folder_shows_its_path_in_the_destination_list()
    {
        var state = Apply(
            Browsing() with { History = [@"D:\old"] },
            new Msg.NewTab(),
            new Msg.CopyToOtherPane(IsMove: false));

        // The copy is on the same folder as the source, so it is not offered; history is.
        var row = Assert.Single(StateProjection.ProjectPicker(state)!.Rows);
        Assert.Equal("履歴", row.Detail);
        Assert.False(row.IsCurrent);

        var other = state with
        {
            Picker = null,
            OtherTabs =
            [
                state.OtherTabs[0] with
                {
                    PendingJumps = [new PendingJump(@"E:\pics", null)],
                },
            ],
        };
        var vm = StateProjection.ProjectPicker(Apply(other, new Msg.CopyToOtherPane(IsMove: false)))!;

        Assert.Equal("タブ: pics", vm.Rows[0].Label);
        Assert.Equal(@"E:\pics", vm.Rows[0].Detail);
    }
}
