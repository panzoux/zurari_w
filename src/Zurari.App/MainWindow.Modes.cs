using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The mode bar of <see cref="MainWindow"/>: the text box a <c>/</c> search or a Leap is typed into,
/// in the path bar's place, and the paths a click turns into an address box. Mirrors <c>Transition.Modes.cs</c> in Core. Nothing is decided here: the
/// text box reports what was typed, <see cref="KeyMap"/> names the keys a mode owns, and the bar is
/// redrawn from <see cref="StateProjection.ProjectModeBar"/>.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Brush StatusBrush = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80));

    private static readonly Brush ErrorBrush = Brushes.Red;

    /// <summary>The mode <see cref="RenderModeBar"/> last drew, to notice one opening or closing.</summary>
    private (StateProjection.ModeBarKind Kind, bool OnTop) shownMode;

    /// <summary>
    /// Set while <see cref="RenderModeBar"/> writes the text box, so the <c>TextChanged</c> that write
    /// raises is not reported back as typing.
    /// </summary>
    private bool syncingModeBox;

    private void RenderModeBar(AppState state)
    {
        var bar = StateProjection.ProjectModeBar(state);
        var open = bar.Kind != StateProjection.ModeBarKind.Hidden;
        var box = bar.OnTop ? TopPathBox : ModeBox;
        PathBarText.Visibility = open && !bar.OnTop ? Visibility.Collapsed : Visibility.Visible;
        ModeBar.Visibility = open && !bar.OnTop ? Visibility.Visible : Visibility.Collapsed;
        TopPathText.Visibility = open && bar.OnTop ? Visibility.Collapsed : Visibility.Visible;
        TopPathBox.Visibility = open && bar.OnTop ? Visibility.Visible : Visibility.Collapsed;
        ModePrefix.Text = bar.Prefix;
        ModeStatus.Text = bar.Status;
        ModeStatus.Foreground = bar.IsError ? ErrorBrush : StatusBrush;

        // Written only when it differs: rewriting what was just typed would move the caret.
        if (!string.Equals(box.Text, bar.Text, StringComparison.Ordinal))
        {
            syncingModeBox = true;
            try
            {
                box.Text = bar.Text;
                box.CaretIndex = bar.Text.Length;
            }
            finally
            {
                syncingModeBox = false;
            }
        }

        if (shownMode == (bar.Kind, bar.OnTop))
        {
            return;
        }

        shownMode = (bar.Kind, bar.OnTop);
        if (open)
        {
            // After the key that opened the mode has finished being handled, so that key is never
            // typed into the box it opened. The address starts all selected, so typing replaces it
            // (Explorer's Ctrl+L) and Ctrl+C copies it.
            var selectAll = bar.Kind == StateProjection.ModeBarKind.Address;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                Keyboard.Focus(box);
                if (selectAll)
                {
                    box.SelectAll();
                }
            });
        }
        else if (ModeBox.IsKeyboardFocusWithin || TopPathBox.IsKeyboardFocusWithin)
        {
            FocusRow(state.FocusedPane);
        }
    }

    /// <summary>A click on a path - the top pane's between the panes, or the one at the bottom - opens it for editing.</summary>
    private void OnPathMouseDown(object sender, MouseButtonEventArgs e)
    {
        // The path bar is outside what a dialog covers, but the dialog still has the keyboard. A click
        // inside the open box is the box's own.
        var state = loop.State;
        if (state.Picker is not null || state.ReportView is not null || state.AskingJob is not null
            || e.OriginalSource is not System.Windows.Controls.TextBlock and not System.Windows.Controls.Grid)
        {
            return;
        }

        // The keyboard goes to that pane first: whatever box was open closes the way it does on any
        // click elsewhere, and the pane becomes the focused one.
        var row = ReferenceEquals(((FrameworkElement)sender).Parent, TopPathBar) ? 0 : state.Panes.Length - 1;
        Keyboard.Focus(rows[row].ColumnBrowser);
        if (PaneInRow(row) is { } pane)
        {
            Dispatch(new Msg.BeginPathEdit(pane));
        }

        e.Handled = true;
    }

    private void OnModeBoxTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (syncingModeBox)
        {
            return;
        }

        var pane = loop.State.Focused;
        if (loop.State.Address is not null)
        {
            Dispatch(new Msg.AddressTextChanged(((System.Windows.Controls.TextBox)sender).Text));
        }
        else if (pane.Search is not null)
        {
            Dispatch(new Msg.SearchTextChanged(ModeBox.Text));
        }
        else if (pane.Leap is not null)
        {
            Dispatch(new Msg.LeapTextChanged(ModeBox.Text));
        }
    }

    private void OnModeBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var state = loop.State;
        var key = EffectiveKey(e);

        // A key the IME is using is not ours: Enter there ends a conversion, not the search. Except
        // the / of a Leap, which steps into the folder with the IME on too.
        if (e.Key == Key.ImeProcessed && !(state.Focused.Leap is not null && key is Key.OemQuestion or Key.Divide))
        {
            return;
        }

        var msg = state.Address is not null
            ? KeyMap.ResolveAddressKey(key, Keyboard.Modifiers)
            : state.Focused.Search is not null
            ? KeyMap.ResolveSearchKey(key, Keyboard.Modifiers)
            : state.Focused.Leap is not null
                ? KeyMap.ResolveLeapKey(key, Keyboard.Modifiers, state, ModeBox.Text.Length == 0)
                : null;
        if (ColumnBrowser.InputTraceEnabled)
        {
            Trace.WriteLine(InputTrace.Resolution("modeKey", msg?.ToString() ?? "(typed)"));
        }

        if (msg is not null)
        {
            Dispatch(msg);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Focus moving elsewhere in the window - a click in a pane - confirms the mode where it stands.
    /// Leaving the window (Alt+Tab) does not: there is nowhere new for focus to be (<c>NewFocus</c> is
    /// <c>null</c>), and coming back should find the search still open.
    /// </summary>
    private void OnModeBoxLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is null)
        {
            return;
        }

        var pane = loop.State.Focused;
        if (loop.State.Address is not null)
        {
            // Unlike a search, an address half typed is not a destination: clicking away cancels it.
            Dispatch(new Msg.EndAddress(Submit: false));
        }
        else if (pane.Search is not null)
        {
            Dispatch(new Msg.EndSearch(Restore: false));
        }
        else if (pane.Leap is not null)
        {
            Dispatch(new Msg.EndLeap(Restore: false));
        }
    }
}
