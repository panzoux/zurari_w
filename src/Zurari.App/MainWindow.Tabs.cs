using System.Windows;
using System.Windows.Input;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The tab bar of <see cref="MainWindow"/> (7f), drawn from <see cref="StateProjection.ProjectTabs"/>.
/// The <see cref="TabStrip"/> reports what the mouse asked for; Core decides what it means.
/// </summary>
internal sealed partial class MainWindow
{
    private void WireTabBar()
    {
        TabBar.TabClicked += (_, e) => DispatchFromTabBar(new Msg.ActivateTab(new TabId(e.Id)));
        TabBar.CloseRequested += (_, e) => DispatchFromTabBar(new Msg.CloseTab(new TabId(e.Id)));
        TabBar.NewTabRequested += (_, _) => DispatchFromTabBar(new Msg.NewTab());
        TabBar.TabListRequested += (_, _) => ToggleTabList();
    }

    /// <summary>
    /// ▾: opens the tab list, or closes it when it is the list that is open. Closing is asked for
    /// directly: <see cref="DispatchFromTabBar"/> moves the keyboard first, which would cancel the
    /// list and the message would then open it again.
    /// </summary>
    private void ToggleTabList()
    {
        if (loop.State.Picker?.Kind == PickerKind.Tabs)
        {
            Dispatch(new Msg.PickerCancel());
            return;
        }

        DispatchFromTabBar(new Msg.OpenPicker(PickerKind.Tabs));
    }

    private void RenderTabs(AppState state)
    {
        // Like the tab keys, the bar does nothing while a question or the report window is up. Their
        // layers cover only what is below the bar.
        TabBar.IsHitTestVisible = TabBarTakesMouse(state);
        TabBar.Visibility = state.TabBarHidden ? Visibility.Collapsed : Visibility.Visible;
        if (state.TabBarHidden)
        {
            return;
        }

        var tabs = StateProjection.ProjectTabs(state);
        var items = new TabStripItem[tabs.Count];
        for (var i = 0; i < items.Length; i++)
        {
            var tab = tabs[i];
            items[i] = new TabStripItem(tab.TabId.Value, tab.Main, tab.Rest, tab.Tooltip, tab.IsActive, tab.IsSplit);
        }

        TabBar.Show(items);
    }

    private static bool TabBarTakesMouse(AppState state) => state.AskingJob is null && state.ReportView is null;

    /// <summary>
    /// Sends what the tab bar asked for, with the keyboard in the focused pane before and after. A
    /// press on the bar moves no focus by itself, so an open text box or picker is closed here the
    /// way a click in a pane closes it: a search or Leap is confirmed; a rename, the address bar and
    /// the picker are cancelled.
    /// </summary>
    private void DispatchFromTabBar(Msg msg)
    {
        // Asked again: a button pressed before a question came up is released after it.
        if (!TabBarTakesMouse(loop.State))
        {
            return;
        }

        // The rename editor is inside the browser, so "focus is within" is not enough to leave it.
        var browser = rows[loop.State.FocusedPane].ColumnBrowser;
        if (IsEditingText() || !browser.IsKeyboardFocusWithin)
        {
            Keyboard.Focus(browser);
        }

        Dispatch(msg);
        FocusRow(loop.State.FocusedPane);
    }
}
