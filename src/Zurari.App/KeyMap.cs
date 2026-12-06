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
/// The plain letters claimed in normal mode are <c>S</c> (sort), <c>o</c>, <c>c</c> and <c>m</c>
/// (the split: sync to, copy to and move to the other pane - with one pane, <c>c</c>/<c>m</c> ask where
/// to), and <c>b</c> / <c>h</c> (the pins and the history, 7c). Shift+B pins the folder under the cursor
/// like Ctrl+B, and Ctrl+L opens the address bar. Incremental search opens on <c>/</c> and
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

        // The job strip's buttons answer to Alt + their underlined letter (the Windows accelerator
        // convention), so no plain key loses its meaning while a job waits.
        if (WaitingJob(state) is { } waiting && ResolveConflictKey(key, modifiers, waiting.JobId) is { } answer)
        {
            return answer;
        }

        return (key, modifiers) switch
        {
            (Key.X, ModifierKeys.Alt) when FinishedJob(state) is { } finished => new Msg.JobDismissed(finished.JobId),
            (Key.S, ModifierKeys.None) => new Msg.EnterSortMode(),
            (Key.OemPeriod, ModifierKeys.Control | ModifierKeys.Shift) => new Msg.ToggleHiddenFiles(),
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
            _ => null,
        };
    }

    /// <summary>
    /// The message for a key the open picker owns, or <c>null</c> to let its text box have it. ↑↓ and
    /// Ctrl+P / Ctrl+N move the highlight (PageUp / PageDown by ten), Enter confirms, Esc closes.
    /// </summary>
    public static Msg? ResolvePickerKey(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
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
    /// The conflict prompt's keys - Alt + the underlined letter of the job strip's 上書き(O) /
    /// スキップ(S) / 中止(C) buttons - or <c>null</c> for any other key, which then means what it always does.
    /// </summary>
    public static Msg? ResolveConflictKey(Key key, ModifierKeys modifiers, int jobId) => (key, modifiers) switch
    {
        (Key.O, ModifierKeys.Alt) => new Msg.JobConflictResolved(jobId, ConflictDecision.Overwrite),
        (Key.S, ModifierKeys.Alt) => new Msg.JobConflictResolved(jobId, ConflictDecision.Skip),
        (Key.C, ModifierKeys.Alt) => new Msg.JobConflictResolved(jobId, ConflictDecision.Cancel),
        _ => null,
    };

    /// <summary>The first job waiting on the conflict prompt, or <c>null</c>.</summary>
    private static Job? WaitingJob(AppState state) =>
        state.Jobs.IsDefaultOrEmpty || !NothingElseOpen(state) ? null : FindJob(state, job => job.Status == JobStatus.WaitingConflict);

    /// <summary>The first finished job still on the strip - what <c>x</c> closes - or <c>null</c>.</summary>
    private static Job? FinishedJob(AppState state) =>
        state.Jobs.IsDefaultOrEmpty || !NothingElseOpen(state)
            ? null
            : FindJob(state, job => job.Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled);

    /// <summary>
    /// No window, bar or mode of its own is taking keys - one job key at a time, from the main window.
    /// </summary>
    private static bool NothingElseOpen(AppState state) =>
        state.InputMode == Core.InputMode.Normal && state.ReportView is null && state.Picker is null
        && state.Address is null && state.Rename is null;

    private static Job? FindJob(AppState state, Predicate<Job> match)
    {
        foreach (var job in state.Jobs)
        {
            if (match(job))
            {
                return job;
            }
        }

        return null;
    }

    /// <summary>
    /// The message for a key the report window owns (7d), or <c>null</c>. Its two columns work like the
    /// main window's: ← / → move between the reports and the rows, ↑↓ (Ctrl+P / Ctrl+N, PageUp /
    /// PageDown by ten) within the focused one, Enter goes into a report or to a row's item, Esc
    /// closes. Space, <c>a</c> and <c>u</c> are 7e's (tick, tick all, undo).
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
        (Key.Escape, ModifierKeys.None) or (Key.L, ModifierKeys.Shift) => new Msg.CloseReports(),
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
        ResolveNormal(key, modifiers, AppState.Initial) is Msg.CopyToOtherPane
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
        public sealed record Act(Msg Msg) : SortKeyOutcome;

        /// <summary>A modifier on its own, still waiting for the key it modifies.</summary>
        public sealed record Ignore : SortKeyOutcome;

        /// <summary>Not a sort key: close the mode, then let the key go where it would have gone.</summary>
        public sealed record Close : SortKeyOutcome;

        /// <summary>
        /// Close the mode and do nothing else: the key's normal meaning would start a job or delete
        /// (<c>c</c>/<c>m</c> copy or move, Delete, Ctrl+V).
        /// </summary>
        public sealed record CloseAndSwallow : SortKeyOutcome;
    }
}
