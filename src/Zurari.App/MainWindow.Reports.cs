using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The operation report window of <see cref="MainWindow"/> (7d, Shift+L). Drawn from
/// <see cref="StateProjection.ProjectReport"/>; <see cref="KeyMap.ResolveReportKey"/> names its keys.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The window as <see cref="RenderReport"/> last drew it, to notice it opening or closing.</summary>
    private ReportViewState? shownReport;

    /// <summary>The report list and rows last handed over, reused while the reports and the shown report are the same.</summary>
    private (System.Collections.Immutable.ImmutableArray<OperationReport> Reports, int ReportId,
        IReadOnlyList<ReportListItem> List, IReadOnlyList<ReportRowItem> Rows) reportCache;

    private bool reportWired;

    private void RenderReport(AppState state)
    {
        if (!reportWired)
        {
            reportWired = true;
            Report.ReportClicked += (_, e) =>
            {
                // A click moves the keys to the column clicked in, as in the main window.
                Dispatch(new Msg.ReportFocus(Reports: true));
                Dispatch(new Msg.ReportSwitch(e.Index - CurrentReportIndex()));
            };
            Report.RowClicked += (_, e) =>
            {
                Dispatch(new Msg.ReportFocus(Reports: false));
                Dispatch(new Msg.ReportSelect(e.Index));
            };
            Report.RowActivated += (_, e) =>
            {
                Dispatch(new Msg.ReportFocus(Reports: false));
                Dispatch(new Msg.ReportSelect(e.Index));
                Dispatch(new Msg.ReportConfirm());
            };
            Report.TickClicked += (_, e) =>
            {
                Dispatch(new Msg.ReportFocus(Reports: false));
                Dispatch(new Msg.ReportSelect(e.Index));
                Dispatch(new Msg.ReportToggleTick());
            };
            ReversalQuestion.GoClicked += (_, _) => Dispatch(new Msg.ReversalAnswered(Go: true));
            ReversalQuestion.StopClicked += (_, _) => Dispatch(new Msg.ReversalAnswered(Go: false));
            Report.LostKeyboardFocus += OnReportLostKeyboardFocus;
        }

        var view = state.ReportView;
        if (StateProjection.ProjectReport(state) is { } vm && view is not null)
        {
            // Moving the highlight keeps the same lists, so the window does not rebuild its rows.
            if (state.Reports != reportCache.Reports || view.ReportId != reportCache.ReportId)
            {
                reportCache = (state.Reports, view.ReportId, vm.Reports, vm.Rows);
            }

            Report.Show(
                vm.Title, vm.Counts, reportCache.List, vm.SelectedReport, reportCache.Rows, vm.SelectedRow, vm.Detail,
                vm.RowsFocused, vm.Help, view.Ticked, vm.UndoColumn);
            if (shownReport is null)
            {
                ReportLayer.Visibility = Visibility.Visible;

                // After the key that opened it has been handled.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(Report));
            }
        }
        else if (shownReport is not null)
        {
            ReportLayer.Visibility = Visibility.Collapsed;
            reportCache = default;
            if (Report.IsKeyboardFocusWithin)
            {
                FocusRow(state.FocusedPane);
            }
        }

        if (StateProjection.ProjectReversal(state) is { } question)
        {
            ReversalQuestion.Show(question.Heading, question.Reasons, question.CanGo, question.Help);
            ReversalLayer.Visibility = Visibility.Visible;
        }
        else
        {
            ReversalLayer.Visibility = Visibility.Collapsed;
        }

        shownReport = view;
    }

    private int CurrentReportIndex()
    {
        var state = loop.State;
        for (var i = 0; i < state.Reports.Length; i++)
        {
            if (state.Reports[i].Id == state.ReportView?.ReportId)
            {
                return i;
            }
        }

        return 0;
    }

    private void OnReportPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var msg = loop.State.ReportView?.Check is { IsAsking: true }
            ? KeyMap.ResolveReversalKey(EffectiveKey(e), Keyboard.Modifiers)
            : KeyMap.ResolveReportKey(EffectiveKey(e), Keyboard.Modifiers);
        if (ColumnBrowser.InputTraceEnabled)
        {
            Trace.WriteLine(InputTrace.Resolution("reportKey", msg?.ToString() ?? "(none)"));
        }

        if (msg is not null)
        {
            Dispatch(msg);
        }

        // Every key stays here: nothing behind the window should act while it is open.
        e.Handled = true;
    }

    /// <summary>A click on the dimmed panes around the window closes it, as Esc would.</summary>
    private void OnReportLayerMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ReportLayer))
        {
            Dispatch(new Msg.CloseReports());
            e.Handled = true;
        }
    }

    /// <summary>Focus moving elsewhere in the window closes it; leaving the window (Alt+Tab) does not.</summary>
    private void OnReportLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not null && loop.State.ReportView is not null && !Report.IsKeyboardFocusWithin)
        {
            Dispatch(new Msg.CloseReports());
        }
    }
}
