using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The same-name dialog of <see cref="MainWindow"/> (7d): modal while a job asks about one item.
/// Drawn from <see cref="StateProjection.ProjectConflict"/>; its keys are
/// <see cref="KeyMap.ResolveConflictDialogKey"/> and <see cref="KeyMap.ResolveConflictRenameKey"/>,
/// taken in <see cref="OnConflictPreviewKey"/> before anything else can see them.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What the dialog showed last time: nothing, the question, or the new-name box.</summary>
    private (bool Shown, bool Renaming) shownConflict;

    private bool conflictWired;

    private void RenderConflict(AppState state)
    {
        if (!conflictWired)
        {
            conflictWired = true;
            Conflict.ChoiceClicked += OnConflictChoiceClicked;
            Conflict.NameTextChanged += (_, _) => Dispatch(new Msg.ConflictRenameTextChanged(Conflict.NameText));
        }

        if (StateProjection.ProjectConflict(state) is { } vm)
        {
            if (vm.Renaming)
            {
                Conflict.ShowRename(vm.Heading, vm.SourceName, vm.Text, vm.Error, vm.Help);
            }
            else
            {
                Conflict.ShowQuestion(vm.Heading, vm.SourceLine, vm.DestLine, vm.Help);
            }

            ConflictLayer.Visibility = Visibility.Visible;
            if (shownConflict != (true, vm.Renaming))
            {
                // After the key that changed it has been handled.
                IInputElement target = vm.Renaming ? Conflict.NameBox : Conflict;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(target));
            }

            shownConflict = (true, vm.Renaming);
        }
        else if (shownConflict.Shown)
        {
            ConflictLayer.Visibility = Visibility.Collapsed;
            shownConflict = default;
            FocusRow(state.FocusedPane);
        }
    }

    /// <summary>
    /// While a job asks, every key belongs to the dialog: nothing behind it may act. In the
    /// new-name box only Enter and Esc are taken; the rest is typing. Returns whether it took the key.
    /// </summary>
    private bool OnConflictPreviewKey(KeyEventArgs e)
    {
        if (loop.State.AskingJob is not { } job)
        {
            return false;
        }

        var key = EffectiveKey(e);
        if (loop.State.ConflictRename is not null)
        {
            // Enter and Esc the IME is using end or drop a conversion, not the box.
            if (e.Key != Key.ImeProcessed && KeyMap.ResolveConflictRenameKey(key, Keyboard.Modifiers) is { } end)
            {
                Dispatch(end);
                e.Handled = true;
            }

            return true;
        }

        if (KeyMap.ResolveConflictDialogKey(key, Keyboard.Modifiers, job.JobId) is { } msg)
        {
            Dispatch(msg);
        }

        e.Handled = true;
        return true;
    }

    private void OnConflictChoiceClicked(object? sender, ConflictChoiceEventArgs e)
    {
        if (loop.State.AskingJob is not { } job)
        {
            return;
        }

        var toRest = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        Msg msg = e.Choice switch
        {
            ConflictChoice.Overwrite => new Msg.JobConflictResolved(job.JobId, ConflictDecision.Overwrite, toRest),
            ConflictChoice.OverwriteIfNewer => new Msg.JobConflictResolved(job.JobId, ConflictDecision.OverwriteIfNewer, toRest),
            ConflictChoice.Skip => new Msg.JobConflictResolved(job.JobId, ConflictDecision.Skip, toRest),
            ConflictChoice.Rename => new Msg.ConflictRenameBegin(),
            _ => new Msg.JobConflictResolved(job.JobId, ConflictDecision.Cancel),
        };
        Dispatch(msg);
    }
}
