using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Zurari.Controls.Tests;

/// <summary>
/// Keeping a browser's horizontal position and column widths and giving them back
/// (<see cref="ColumnBrowser.CaptureLayout"/> / <see cref="ColumnBrowser.ShowLayout"/>), which is how
/// each pane and tab stays as it was left while rows show one after another.
/// </summary>
public class ColumnBrowserLayoutTests
{
    /// <summary>Three 240px columns fit in this window's ~744px viewport; a fourth does not.</summary>
    private const double WindowWidth = 760;

    private const double WindowHeight = 600;

    [StaFact]
    public void The_captured_layout_is_what_is_on_screen()
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(8, 10, focused: 7) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        var layout = browser.CaptureLayout();

        Assert.True(layout.HorizontalOffset > 0);
        Assert.Equal(Find<ScrollViewer>(browser)[0].HorizontalOffset, layout.HorizontalOffset, precision: 3);
        Assert.Equal(8, layout.Widths.Length);
    }

    [StaFact]
    public void A_layout_not_yet_on_screen_is_already_the_current_one()
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(3, 10) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        browser.ShowLayout(new ColumnBrowserLayout(300, [200, 310]));
        var captured = browser.CaptureLayout();

        Assert.Equal(300, captured.HorizontalOffset);
        Assert.Equal(200, captured.Widths[0]);
        Assert.Equal(310, captured.Widths[1]);
    }

    [StaTheory]
    [InlineData(-1)]
    [InlineData(3)]
    public void A_saved_offset_and_widths_come_back(int focused)
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(2, 10) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        // Far enough left that column 3 is wholly visible, far enough right that column 4 is.
        browser.ShowLayout(new ColumnBrowserLayout(600, [240, 240, 240, 240]));
        browser.Columns = VirtualizationTests.MakeColumns(8, 10, focused);
        Settle();

        Assert.Equal(600, Find<ScrollViewer>(browser)[0].HorizontalOffset, precision: 3);
        Assert.Equal(600, browser.CaptureLayout().HorizontalOffset, precision: 3);
    }

    [StaFact]
    public void A_saved_offset_past_the_columns_is_kept_as_blank_space()
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(8, 10, focused: 7) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        browser.ShowLayout(new ColumnBrowserLayout(400, []));
        browser.Columns = VirtualizationTests.MakeColumns(3, 10, focused: -1);
        Settle();

        Assert.Equal(400, Find<ScrollViewer>(browser)[0].HorizontalOffset, precision: 3);
    }

    [StaFact]
    public void A_layout_captured_from_one_pane_can_be_given_to_its_copy()
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(5, 10, focused: 4) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        browser.ShowLayout(new ColumnBrowserLayout(0, [300, 150]));
        browser.Columns = VirtualizationTests.MakeColumns(5, 10, focused: 4);
        Settle();
        var original = browser.CaptureLayout();

        browser.ShowLayout(ColumnBrowserLayout.Default);
        browser.Columns = VirtualizationTests.MakeColumns(2, 10);
        Settle();
        Assert.Equal(240, Find<ColumnView>(browser)[0].Width);

        browser.ShowLayout(original);
        browser.Columns = VirtualizationTests.MakeColumns(5, 10, focused: 4);
        Settle();

        var views = Find<ColumnView>(browser);
        Assert.Equal(300, views[0].Width);
        Assert.Equal(150, views[1].Width);
        Assert.Equal(original.HorizontalOffset, browser.CaptureLayout().HorizontalOffset, precision: 3);
    }

    [StaFact]
    public void Another_panes_cursor_is_scrolled_to_even_on_the_same_row_number()
    {
        var columns = VirtualizationTests.MakeColumns(1, 10_000);
        var browser = new ColumnBrowser { Columns = [columns[0] with { CursorIndex = 500 }] };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        // The user scrolls away, then the row is given another pane whose cursor is on row 500 too.
        Find<ScrollViewer>(Find<ListBox>(browser)[0])[0].ScrollToTop();
        Settle();
        var calls = 0;
        Find<ColumnView>(browser)[0].ScrollIntoViewInvoked += (_, _) => calls++;

        browser.ShowLayout(ColumnBrowserLayout.Default);
        browser.Columns = [VirtualizationTests.MakeColumns(1, 10_000)[0] with { CursorIndex = 500 }];
        Settle();

        Assert.Equal(1, calls);
        var list = Find<ListBox>(browser)[0];
        var row = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(500));
        var bounds = row.TransformToAncestor(list).TransformBounds(new Rect(0, 0, row.ActualWidth, row.ActualHeight));
        Assert.True(bounds.IntersectsWith(new Rect(0, 0, list.ActualWidth, list.ActualHeight)));
    }

    [StaFact]
    public void An_unfocused_pane_shown_for_the_first_time_has_its_active_column_on_screen()
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(2, 10) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        browser.ShowLayout(ColumnBrowserLayout.Default);
        browser.Columns = UnfocusedColumns(8, active: 6);

        // Read before the screen has caught up, it must still ask for the active column.
        Assert.True(browser.CaptureLayout().RevealsActiveColumn);
        Settle();

        // The child column beside the active one ends at the right edge, as in a focused pane.
        var scroll = Find<ScrollViewer>(browser)[0];
        Assert.Equal((8 * 240) - scroll.ViewportWidth, scroll.HorizontalOffset, precision: 3);
        Assert.False(browser.CaptureLayout().RevealsActiveColumn);
    }

    [StaTheory]
    [InlineData(0)]
    [InlineData(300)]
    public void An_unfocused_pane_left_scrolled_away_from_its_active_column_comes_back_so(double offset)
    {
        var browser = new ColumnBrowser { Columns = VirtualizationTests.MakeColumns(2, 10) };
        using var host = new TestWindow(browser, WindowWidth, WindowHeight);
        Settle();

        browser.ShowLayout(new ColumnBrowserLayout(offset, []));
        browser.Columns = UnfocusedColumns(8, active: 6);
        Settle();

        Assert.Equal(offset, Find<ScrollViewer>(browser)[0].HorizontalOffset, precision: 3);
    }

    private static ColumnVm[] UnfocusedColumns(int count, int active)
    {
        ColumnVm[] columns = [.. VirtualizationTests.MakeColumns(count, 10, focused: -1)];
        columns[active] = columns[active] with { IsActiveInUnfocusedPane = true };
        return columns;
    }

    private static void Settle()
    {
        TestWindow.DoEvents();
        TestWindow.DoEvents();
        TestWindow.DoEvents();
    }

    /// <summary>Every <typeparamref name="T"/> under <paramref name="root"/>, outermost and leftmost first.</summary>
    private static List<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        var found = new List<T>();
        Collect(root, found);
        return found;
    }

    private static void Collect<T>(DependencyObject root, List<T> found)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                found.Add(match);
            }

            Collect(child, found);
        }
    }
}
