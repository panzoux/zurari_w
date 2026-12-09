using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The task panel of <see cref="MainWindow"/> (7d, after rwf's): a log of recent operations
/// (<see cref="StateProjection.ProjectTaskLog"/>) that grows downwards, newest at the bottom, with
/// the running jobs (the <see cref="JobStripRows"/> rows) under it. Alt+T hides and shows it.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Brush LogDone = FrozenBrush(0x1E, 0x7B, 0x1E);
    private static readonly Brush LogPartial = FrozenBrush(0x9A, 0x60, 0x00);
    private static readonly Brush LogFailed = FrozenBrush(0xC0, 0x00, 0x00);

    /// <summary>The reports the log was last built from; the log is rebuilt only when they change.</summary>
    private System.Collections.Immutable.ImmutableArray<OperationReport> loggedReports;

    /// <summary>What the panel last scrolled to the bottom for.</summary>
    private (System.Collections.Immutable.ImmutableArray<OperationReport> Reports, int Jobs) scrolledFor;

    private void RenderTaskPanel(AppState state)
    {
        if (state.Reports != loggedReports)
        {
            loggedReports = state.Reports;
            TaskLog.Children.Clear();
            foreach (var line in StateProjection.ProjectTaskLog(state))
            {
                TaskLog.Children.Add(new TextBlock
                {
                    Text = line.Text,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = line.Tone switch
                    {
                        StateProjection.TaskLogTone.Failed => LogFailed,
                        StateProjection.TaskLogTone.Partial => LogPartial,
                        _ => LogDone,
                    },
                });
            }
        }

        // Follow the bottom, where the newest line and the running jobs are.
        if (state.Reports != scrolledFor.Reports || state.Jobs.Length != scrolledFor.Jobs)
        {
            scrolledFor = (state.Reports, state.Jobs.Length);
            // Once the new lines are laid out, or the end is still the old one.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, TaskScroll.ScrollToEnd);
        }

        var empty = state.Jobs.IsEmpty && state.Reports.IsEmpty;
        TaskPanel.Visibility = state.TaskPanelHidden || empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
