using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Zurari.App.Tests;

/// <summary>The preview's splitter and its hiding, on a laid-out <see cref="PaneView"/> without a window.</summary>
public class PaneViewPreviewTests
{
    private static PaneView LaidOut()
    {
        var view = new PaneView();
        Layout(view);
        return view;
    }

    private static void Layout(PaneView view)
    {
        view.Measure(new Size(1000, 400));
        view.Arrange(new Rect(0, 0, 1000, 400));
        view.UpdateLayout();
    }

    [StaFact]
    public void A_splitter_drag_reports_the_width_at_every_step_and_once_finished()
    {
        var view = LaidOut();
        var splitter = (GridSplitter)view.FindName("PreviewSplitter");
        var seen = new List<(double Width, bool Finished)>();
        view.PreviewWidthChanged += (_, e) => seen.Add((e.Width, e.Finished));

        splitter.RaiseEvent(new DragStartedEventArgs(0, 0));
        splitter.RaiseEvent(new DragDeltaEventArgs(-40, 0));
        Layout(view);
        splitter.RaiseEvent(new DragDeltaEventArgs(-20, 0));
        splitter.RaiseEvent(new DragCompletedEventArgs(-60, 0, canceled: false));

        Assert.Equal([(320, false), (340, false), (340, true)], seen);
    }

    [StaFact]
    public void Hiding_gives_the_columns_the_whole_width_and_showing_brings_the_latest_width_back()
    {
        var view = LaidOut();
        var before = view.ColumnBrowser.ActualWidth;

        view.ShowPreview(false);
        Layout(view);
        Assert.Equal(0, view.PreviewWidth);
        Assert.Equal(before + 280 + 6, view.ColumnBrowser.ActualWidth);

        view.PreviewWidth = 300;
        Layout(view);
        Assert.Equal(0, view.PreviewWidth);

        view.ShowPreview(true);
        Layout(view);
        Assert.Equal(300, view.PreviewWidth);
        Assert.Equal(before - 20, view.ColumnBrowser.ActualWidth);
    }
}
