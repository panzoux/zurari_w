using System.Windows.Input;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// What the sort and hidden-file keys mean. Pure so the whole table is tested directly; which
/// window event asks it is the business of <see cref="MainWindow"/>.
/// </summary>
/// <remarks>
/// <para>
/// Sort is a mode rather than a set of chords: <c>S</c> opens it, and the next key decides - a
/// field (choosing the one in use again flips it, so <c>S N</c> twice reverses name order), Shift
/// with a field for descending, or <c>D</c> for folders first. Any of those closes the mode
/// (Transition does that, not this map). Esc closes it too, and so does any other key, which then
/// goes where it would have gone - navigation keys, <c>o</c>, Ctrl+W and so on.
/// </para>
/// <para>
/// The exception is a key whose normal meaning starts a job or deletes (<c>c</c>, <c>m</c> is a sort
/// key so it stays one, Delete, Shift+Delete, Ctrl+V): it closes the mode and is swallowed
/// (<see cref="SortKeyOutcome.CloseAndSwallow"/>). "Close and carry on" was meant for navigation; a
/// wrong guess among the sort letters must never copy or delete files.
/// </para>
/// <para>
/// Tab and Shift+Tab are owned only while split, and both focus the other pane.
/// </para>
/// <para>
/// Window tabs (7f): Ctrl+T opens a copy of the current tab, Ctrl+F4 closes it, Ctrl+Tab / Ctrl+PageDown
/// and Ctrl+Shift+Tab / Ctrl+PageUp step through them, Ctrl+1 … Ctrl+8 show the tab at that place and
/// Ctrl+9 the last one (digit row or numpad), and Ctrl+Shift+PageUp / PageDown move the current tab
/// left / right. Ctrl+W stays the split's. These are taken before the focused control sees them
/// (<see cref="IsTakenEarly"/>), and holding Ctrl+T or Ctrl+F4 down acts once
/// (<see cref="SwallowsRepeat"/>). Ctrl+Shift+B hides and shows the tab bar; it clashes with nothing,
/// so it is not taken early. Ctrl+Shift+T opens the tab list and, inside it, closes it again; it is
/// treated as a tab key.
/// </para>
/// <para>
/// The plain letters claimed in normal mode are <c>S</c> (sort), <c>o</c>, <c>c</c> and <c>m</c>
/// (the split: sync to, copy to and move to the other pane - with one pane, <c>c</c>/<c>m</c> ask where
/// to), and <c>b</c> / <c>h</c> (the pins and the history, 7c). Shift+B pins the folder under the cursor
/// like Ctrl+B, Shift+K makes a folder where the cursor is (rwf's key), and Ctrl+L opens the address bar. Incremental search opens on <c>/</c> and
/// Leap on F3, as in zrr, and letters that mean nothing yet are left free. Ctrl+C / Ctrl+X / Ctrl+V are
/// the clipboard's and are not touched by <c>c</c>.
/// </para>
/// <para>
/// While a search or Leap is open its text box has the keyboard, and only the keys the mode owns are
/// taken from it (<see cref="ResolveSearchKey"/>, <see cref="ResolveLeapKey"/>); everything else is
/// ordinary typing, IME included.
/// </para>
/// </remarks>
internal static class KeyMap
{
    /// <summary>
    /// The message for a normal-mode key this map owns, or <c>null</c> for any other key. Tab is
    /// owned only while split (<paramref name="state"/> says so): with one pane it is left to WPF.
    /// </summary>
    public static Msg? ResolveNormal(Key key, ModifierKeys modifiers, AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return (key, modifiers) switch
        {
            (Key.T, ModifierKeys.Alt) => new Msg.ToggleTaskPanel(),
            (Key.S, ModifierKeys.None) => new Msg.EnterSortMode(),
            (Key.OemPeriod, ModifierKeys.Control | ModifierKeys.Shift) => new Msg.ToggleHiddenFiles(),
            (Key.V, ModifierKeys.Control | ModifierKeys.Shift) => new Msg.TogglePreview(),
            (Key.B, ModifierKeys.Control | ModifierKeys.Shift) => new Msg.ToggleTabBar(),
            (Key.W, ModifierKeys.Control) => new Msg.ToggleSplit(),
            (Key.Tab, ModifierKeys.None or ModifierKeys.Shift) when state.Panes.Length == 2 =>
                new Msg.FocusPane(state.Panes[1 - state.FocusedPane].Id),
            (Key.O, ModifierKeys.Shift) => new Msg.SwapPanes(),
            (Key.O, ModifierKeys.None) => new Msg.SyncToOtherPane(),
            (Key.C, ModifierKeys.None) => new Msg.CopyToOtherPane(IsMove: false),
            (Key.M, ModifierKeys.None) => new Msg.CopyToOtherPane(IsMove: true),
            (Key.OemMinus or Key.Subtract, ModifierKeys.None) => new Msg.SendToWindow(),
            (Key.OemQuestion or Key.Divide, ModifierKeys.None) => new Msg.BeginSearch(),
            (Key.F3, ModifierKeys.None) => new Msg.BeginLeap(),
            (Key.B, ModifierKeys.None) => new Msg.OpenPicker(PickerKind.Bookmarks),
            (Key.B, ModifierKeys.Shift) => new Msg.PinEntryAtCursor(state.Focused.FocusedRef),
            (Key.H, ModifierKeys.None) => new Msg.OpenPicker(PickerKind.History),
            (Key.L, ModifierKeys.Control) => new Msg.BeginAddress(),
            (Key.L, ModifierKeys.Shift) => new Msg.OpenReports(),
            (Key.K, ModifierKeys.Shift) => new Msg.CreateFolderAtCursor(state.Focused.FocusedRef),
            _ => ResolveTabKey(key, modifiers, state),
        };
    }

    private static Msg? ResolveTabKey(Key key, ModifierKeys modifiers, AppState state) => (key, modifiers) switch
    {
        (Key.T, ModifierKeys.Control) => new Msg.NewTab(),
        (Key.F4, ModifierKeys.Control) => new Msg.CloseTab(),
        (Key.T, ModifierKeys.Control | ModifierKeys.Shift) => new Msg.OpenPicker(PickerKind.Tabs),
        (Key.Tab or Key.PageDown, ModifierKeys.Control) => new Msg.CycleTab(1),
        (Key.Tab, ModifierKeys.Control | ModifierKeys.Shift) or (Key.PageUp, ModifierKeys.Control) =>
            new Msg.CycleTab(-1),
        ( >= Key.D1 and <= Key.D8, ModifierKeys.Control) => new Msg.ActivateTabAt(key - Key.D1),
        ( >= Key.NumPad1 and <= Key.NumPad8, ModifierKeys.Control) => new Msg.ActivateTabAt(key - Key.NumPad1),
        (Key.D9 or Key.NumPad9, ModifierKeys.Control) => new Msg.ActivateTabAt(-1),
        (Key.PageUp, ModifierKeys.Control | ModifierKeys.Shift) =>
            new Msg.MoveTab(state.ActiveTab, state.ActiveTabIndex - 1),
        (Key.PageDown, ModifierKeys.Control | ModifierKeys.Shift) =>
            new Msg.MoveTab(state.ActiveTab, state.ActiveTabIndex + 1),
        _ => null,
    };

    /// <summary>Whether <paramref name="msg"/> is one of the tab keys'.</summary>
    public static bool IsTabCommand(Msg msg) =>
        msg is Msg.NewTab or Msg.CloseTab or Msg.CycleTab or Msg.ActivateTabAt or Msg.MoveTab
            or Msg.OpenPicker { Kind: PickerKind.Tabs };

    /// <summary>
    /// Whether the key behind <paramref name="msg"/> is taken in the window's preview (tunnelling)
    /// event, before the focused control or WPF can use it: Tab and Ctrl+Tab are WPF's focus
    /// navigation, the column list moves its cursor on PageUp / PageDown whatever is held, and Alt
    /// belongs to the menu.
    /// </summary>
    public static bool IsTakenEarly(Msg msg) => msg is Msg.FocusPane or Msg.ToggleTaskPanel || IsTabCommand(msg);

    /// <summary>
    /// Whether an auto-repeat of the key behind <paramref name="msg"/> does nothing: a held key must
    /// not open or close a row of tabs, nor flicker the tab list. Stepping through them may repeat.
    /// </summary>
    public static bool SwallowsRepeat(Msg msg) =>
        msg is Msg.NewTab or Msg.CloseTab or Msg.OpenPicker { Kind: PickerKind.Tabs };

    /// <summary>
    /// The message for a key the open picker owns, or <c>null</c> to let its text box have it. ↑↓ and
    /// Ctrl+P / Ctrl+N move the highlight (PageUp / PageDown by ten), Enter confirms, Esc closes.
    /// The tab list also owns Delete (close the tab) and Ctrl+Shift+T (close the list).
    /// </summary>
    public static Msg? ResolvePickerKey(Key key, ModifierKeys modifiers, PickerKind kind) => (key, modifiers) switch
    {
        (Key.Delete, ModifierKeys.None) when kind == PickerKind.Tabs => new Msg.PickerCloseTab(),
        (Key.T, ModifierKeys.Control | ModifierKeys.Shift) when kind == PickerKind.Tabs => new Msg.PickerCancel(),
        (Key.Up, ModifierKeys.None) or (Key.P, ModifierKeys.Control) => new Msg.PickerStep(-1),
        (Key.Down, ModifierKeys.None) or (Key.N, ModifierKeys.Control) => new Msg.PickerStep(1),
        (Key.PageUp, ModifierKeys.None) => new Msg.PickerStep(-PickerPage),
        (Key.PageDown, ModifierKeys.None) => new Msg.PickerStep(PickerPage),
        (Key.Enter, ModifierKeys.None) => new Msg.PickerConfirm(),
        (Key.Escape, ModifierKeys.None) => new Msg.PickerCancel(),
        _ => null,
    };

    private const int PickerPage = 10;

    /// <summary>
    /// Whether an auto-repeat of <paramref name="key"/>, which the open picker resolved to
    /// <paramref name="msg"/>, does nothing: a held Delete must close one tab, and a held
    /// Ctrl+Shift+T must not close the list it has just opened.
    /// </summary>
    public static bool SwallowsPickerRepeat(Key key, Msg msg) =>
        msg is Msg.PickerCloseTab || (key == Key.T && msg is Msg.PickerCancel);

    /// <summary>
    /// The same-name dialog's keys while it shows its buttons, or <c>null</c> (the key does nothing:
    /// the dialog is modal). The underlined letters, plain or with Alt - O 上書き, N 新しければ上書き,
    /// S スキップ, R 改名, C or Esc キャンセル; Shift with O / N / S answers for this item and every one
    /// after it (rwf's Shift+Enter).
    /// </summary>
    public static Msg? ResolveConflictDialogKey(Key key, ModifierKeys modifiers, int jobId)
    {
        var plain = modifiers & ~ModifierKeys.Alt;
        var toRest = plain == ModifierKeys.Shift;
        if (plain is not (ModifierKeys.None or ModifierKeys.Shift))
        {
            return null;
        }

        return key switch
        {
            Key.O => new Msg.JobConflictResolved(jobId, ConflictDecision.Overwrite, toRest),
            Key.N => new Msg.JobConflictResolved(jobId, ConflictDecision.OverwriteIfNewer, toRest),
            Key.S => new Msg.JobConflictResolved(jobId, ConflictDecision.Skip, toRest),
            Key.R when !toRest => new Msg.ConflictRenameBegin(),
            Key.C or Key.Escape when !toRest => new Msg.JobConflictResolved(jobId, ConflictDecision.Cancel),
            _ => null,
        };
    }

    /// <summary>The 改名 box's own keys - Enter decides, Esc goes back to the buttons - or <c>null</c> for the box.</summary>
    public static Msg? ResolveConflictRenameKey(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.Enter, ModifierKeys.None) => new Msg.ConflictRenameEnd(Submit: true),
        (Key.Escape, ModifierKeys.None) => new Msg.ConflictRenameEnd(Submit: false),
        _ => null,
    };

    /// <summary>
    /// The message for a key the report window owns (7d), or <c>null</c>. Its two columns work like the
    /// main window's: ← / → move between the reports and the rows, ↑↓ (Ctrl+P / Ctrl+N, PageUp /
    /// PageDown by ten) within the focused one, Enter goes into a report or to a row's item, Esc
    /// closes. Space ticks a row, <c>a</c> all of them, <c>u</c> undoes or redoes them (7e).
    /// </summary>
    public static Msg? ResolveReportKey(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.Up, ModifierKeys.None) or (Key.P, ModifierKeys.Control) => new Msg.ReportMove(-1),
        (Key.Down, ModifierKeys.None) or (Key.N, ModifierKeys.Control) => new Msg.ReportMove(1),
        (Key.PageUp, ModifierKeys.None) => new Msg.ReportMove(-PickerPage),
        (Key.PageDown, ModifierKeys.None) => new Msg.ReportMove(PickerPage),
        (Key.Left, ModifierKeys.None) => new Msg.ReportFocus(Reports: true),
        (Key.Right, ModifierKeys.None) => new Msg.ReportFocus(Reports: false),
        (Key.Enter, ModifierKeys.None) => new Msg.ReportConfirm(),
        (Key.Space, ModifierKeys.None) => new Msg.ReportToggleTick(),
        (Key.A, ModifierKeys.None) => new Msg.ReportTickAll(),
        (Key.U, ModifierKeys.None) => new Msg.ReportUndo(),
        (Key.Escape, ModifierKeys.None) or (Key.L, ModifierKeys.Shift) => new Msg.CloseReports(),
        _ => null,
    };

    /// <summary>The message for a key while an undo asks (7e): Y goes ahead with the rest, N or Esc does nothing.</summary>
    public static Msg? ResolveReversalKey(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.Y, ModifierKeys.None) => new Msg.ReversalAnswered(Go: true),
        (Key.N, ModifierKeys.None) or (Key.Escape, ModifierKeys.None) => new Msg.ReversalAnswered(Go: false),
        _ => null,
    };

    /// <summary>The message for a key the address bar owns: Enter goes, Esc cancels. Anything else is typing.</summary>
    public static Msg? ResolveAddressKey(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.Enter, ModifierKeys.None) => new Msg.EndAddress(Submit: true),
        (Key.Escape, ModifierKeys.None) => new Msg.EndAddress(Submit: false),
        _ => null,
    };

    /// <summary>
    /// The message for a key the open search owns, or <c>null</c> to let the text box have it. ↑↓ and
    /// Ctrl+P / Ctrl+N step between matches, Ctrl+R switches to a regular expression, Enter confirms
    /// and Esc goes back to where the search started.
    /// </summary>
    public static Msg? ResolveSearchKey(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.Up, ModifierKeys.None) or (Key.P, ModifierKeys.Control) => new Msg.SearchStep(-1),
        (Key.Down, ModifierKeys.None) or (Key.N, ModifierKeys.Control) => new Msg.SearchStep(1),
        (Key.R, ModifierKeys.Control) => new Msg.ToggleSearchRegex(),
        (Key.Enter, ModifierKeys.None) => new Msg.EndSearch(Restore: false),
        (Key.Escape, ModifierKeys.None) => new Msg.EndSearch(Restore: true),
        _ => null,
    };

    /// <summary>
    /// The message for a key the open Leap owns, or <c>null</c> to let the text box have it.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">The modifiers held.</param>
    /// <param name="state">Where the cursor is: → walks into a folder but confirms on a file.</param>
    /// <param name="boxIsEmpty">
    /// Whether the text box is empty, so Backspace has nothing left to delete and walks back out
    /// instead - zrr's buffer, where deleting the <c>/</c> of <c>mapm/</c> goes back to <c>mapm</c>.
    /// </param>
    public static Msg? ResolveLeapKey(Key key, ModifierKeys modifiers, AppState state, bool boxIsEmpty)
    {
        ArgumentNullException.ThrowIfNull(state);
        var at = state.Focused.FocusedRef;
        return (key, modifiers) switch
        {
            (Key.Up, ModifierKeys.None) or (Key.P, ModifierKeys.Control) => new Msg.CursorUp(at),
            (Key.Down, ModifierKeys.None) or (Key.N, ModifierKeys.Control) => new Msg.CursorDown(at),
            (Key.Right, ModifierKeys.None) => CursorOnFolder(state) ? new Msg.LeapStepIn() : new Msg.EndLeap(Restore: false),
            (Key.OemQuestion or Key.Divide, ModifierKeys.None) => new Msg.LeapStepIn(),
            (Key.Left, ModifierKeys.None) => new Msg.LeapStepOut(),
            (Key.Back, ModifierKeys.None) when boxIsEmpty => new Msg.LeapStepOut(),
            (Key.K, ModifierKeys.Control) => new Msg.LeapToRoot(),
            (Key.U, ModifierKeys.Control) => new Msg.LeapTextChanged(string.Empty),
            (Key.Enter or Key.F3, ModifierKeys.None) => new Msg.EndLeap(Restore: false),
            (Key.Escape, ModifierKeys.None) => new Msg.EndLeap(Restore: true),
            _ => null,
        };
    }

    private static bool CursorOnFolder(AppState state) =>
        state.Focused.FocusedColumnOrNull is { } column
        && column.Cursor >= 0
        && column.Cursor < column.Entries.Length
        && column.Entries[column.Cursor].Kind is Core.EntryKind.Directory or Core.EntryKind.Drive;

    /// <summary>What a key means while sort mode is open.</summary>
    public static SortKeyOutcome ResolveSortMode(Key key, ModifierKeys modifiers)
    {
        // Shift is pressed before its letter and arrives as a key of its own. Closing the mode on it
        // would make Shift+N impossible to type.
        if (IsModifierKey(key))
        {
            return new SortKeyOutcome.Ignore();
        }

        if (FieldFor(key) is { } field && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            return new SortKeyOutcome.Act(
                modifiers == ModifierKeys.Shift ? new Msg.SetSortDescending(field) : new Msg.SetSortMode(field));
        }

        // A key that would start a job or delete must not act as a side effect of closing the mode:
        // someone typing sort letters who guesses a wrong one should not copy or delete files.
        if (StartsJobOrDeletes(key, modifiers))
        {
            return new SortKeyOutcome.CloseAndSwallow();
        }

        return (key, modifiers) switch
        {
            (Key.D, ModifierKeys.None) => new SortKeyOutcome.Act(new Msg.ToggleDirectoriesFirst()),
            (Key.Escape, ModifierKeys.None) => new SortKeyOutcome.Act(new Msg.ExitSortMode()),
            _ => new SortKeyOutcome.Close(),
        };
    }

    private static bool StartsJobOrDeletes(Key key, ModifierKeys modifiers) =>
        ResolveNormal(key, modifiers, AppState.Initial) is Msg.CopyToOtherPane or Msg.CreateFolderAtCursor
        || (key == Key.Delete && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        || (key == Key.V && modifiers == ModifierKeys.Control);

    private static SortMode? FieldFor(Key key) => key switch
    {
        Key.N => SortMode.Name,
        Key.E => SortMode.Extension,
        Key.S => SortMode.Size,
        Key.M => SortMode.Modified,
        _ => null,
    };

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.System or Key.LWin or Key.RWin;

    /// <summary>What a key does to an open sort mode.</summary>
    internal abstract record SortKeyOutcome
    {
        /// <summary>A sort key: dispatch <paramref name="Msg"/>, which also closes the mode.</summary>
        internal sealed record Act(Msg Msg) : SortKeyOutcome;

        /// <summary>A modifier on its own, still waiting for the key it modifies.</summary>
        internal sealed record Ignore : SortKeyOutcome;

        /// <summary>Not a sort key: close the mode, then let the key go where it would have gone.</summary>
        internal sealed record Close : SortKeyOutcome;

        /// <summary>
        /// Close the mode and do nothing else: the key's normal meaning would start a job or delete
        /// (<c>c</c>/<c>m</c> copy or move, Shift+K, Delete, Ctrl+V).
        /// </summary>
        internal sealed record CloseAndSwallow : SortKeyOutcome;
    }
}
