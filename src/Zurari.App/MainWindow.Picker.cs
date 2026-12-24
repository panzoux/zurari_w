using System.Collections.Immutable;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The list picker of <see cref="MainWindow"/> (7c): pins, history, the destination of <c>c</c> /
/// <c>m</c> with one pane, and the tab list (7f). Drawn from <see cref="StateProjection.ProjectPicker"/>; the picker reports
/// typing, clicks and keys, and <see cref="KeyMap.ResolvePickerKey"/> names the keys it owns.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The picker <see cref="RenderPicker"/> last drew, to notice one opening or closing.</summary>
    private PickerState? shownPicker;

    /// <summary>The rows last handed to the picker, reused while the visible set is the same.</summary>
    private IReadOnlyList<ListPickerItem> pickerRows = [];

    private ImmutableArray<int> pickerVisible;

    private bool pickerWired;

    private void RenderPicker(AppState state)
    {
        if (!pickerWired)
        {
            pickerWired = true;
            Picker.TextEdited += (_, e) => Dispatch(new Msg.PickerTextChanged(e.Text));
            Picker.RowClicked += (_, e) => Dispatch(new Msg.PickerSelect(e.Index));
            Picker.RowActivated += (_, e) =>
            {
                Dispatch(new Msg.PickerSelect(e.Index));
                Dispatch(new Msg.PickerConfirm());
            };
            Picker.RowChosen += (_, e) => OnPickerRowChosen(e.Index);
            PreviewMouseDown += OnWindowPreviewMouseDown;
            Picker.Input.LostKeyboardFocus += OnPickerLostKeyboardFocus;
        }

        var picker = state.Picker;
        if (StateProjection.ProjectPicker(state) is { } vm && picker is not null)
        {
            // Rebuilding the rows only when the visible set changed keeps ↑↓ cheap on a long history.
            if (picker.Visible != pickerVisible || shownPicker is null || picker.Items != shownPicker.Items)
            {
                pickerVisible = picker.Visible;
                pickerRows = vm.Rows;
            }

            Picker.Show(vm.Title, vm.Text, pickerRows, vm.Selected, vm.Count);
            if (shownPicker is null)
            {
                PickerLayer.Visibility = Visibility.Visible;

                // After the key that opened it has been handled, so that key is not typed into the box.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(Picker.Input));
            }
        }
        else if (shownPicker is not null)
        {
            PickerLayer.Visibility = Visibility.Collapsed;
            pickerVisible = default;
            pickerRows = [];
            if (Picker.Input.IsKeyboardFocusWithin)
            {
                FocusRow(state.FocusedPane);
            }
        }

        shownPicker = picker;
    }

    private void OnPickerPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var msg = PickerKeyMessage(e);
        if (ColumnBrowser.InputTraceEnabled)
        {
            Trace.WriteLine(InputTrace.Resolution("pickerKey", msg?.ToString() ?? "(typed)"));
        }

        if (msg is not null)
        {
            e.Handled = true;
            if (!(e.IsRepeat && KeyMap.SwallowsPickerRepeat(EffectiveKey(e), msg)))
            {
                Dispatch(msg);
            }
        }
    }

    private Msg? PickerKeyMessage(KeyEventArgs e)
    {
        // A key the IME is using is not ours: Enter there ends a conversion, Delete edits it.
        if (loop.State.Picker is not { } picker || e.Key == Key.ImeProcessed)
        {
            return null;
        }

        return KeyMap.ResolvePickerKey(EffectiveKey(e), Keyboard.Modifiers, picker.Kind);
    }

    /// <summary>
    /// Set when a click has closed the list, until the next first press: the second press of a double
    /// click would otherwise land on the pane that was behind the list, and open a file there.
    /// </summary>
    private bool clickClosedPicker;

    /// <summary>One click is enough in the tab list. The others keep the double click: one of them starts a copy.</summary>
    private void OnPickerRowChosen(int index)
    {
        if (loop.State.Picker?.Kind != PickerKind.Tabs)
        {
            return;
        }

        clickClosedPicker = true;
        Dispatch(new Msg.PickerSelect(index));
        Dispatch(new Msg.PickerConfirm());
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1)
        {
            clickClosedPicker = false;
        }
        else if (clickClosedPicker)
        {
            e.Handled = true;
        }
    }

    /// <summary>A click on the dimmed panes around the picker closes it, as Esc would.</summary>
    private void OnPickerLayerMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PickerLayer))
        {
            Dispatch(new Msg.PickerCancel());
            e.Handled = true;
        }
    }

    /// <summary>
    /// Focus moving elsewhere in the window closes the picker. Leaving the window (Alt+Tab) does not:
    /// coming back should find it still open.
    /// </summary>
    private void OnPickerLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not null && loop.State.Picker is not null)
        {
            Dispatch(new Msg.PickerCancel());
        }
    }
}
