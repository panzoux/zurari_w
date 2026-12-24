using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Zurari.Controls;

namespace Zurari.Controls.Tests;

/// <summary>The tab bar (7f): it shows what it is told and reports only what the mouse asked for.</summary>
public class TabStripTests
{
    private static TabStripItem Tab(int id, bool active = false, string? name = null) =>
        new(id, name ?? $"tab{id}", string.Empty, $@"C:\tab{id}", active, IsSplit: false);

    private static TabStripItem[] Tabs(int count, int active)
    {
        var tabs = new TabStripItem[count];
        for (var i = 0; i < count; i++)
        {
            tabs[i] = Tab(i, i == active);
        }

        return tabs;
    }

    [StaFact]
    public void Tabs_keep_their_headers_when_they_move_or_change_and_closed_ones_go()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        strip.Show([Tab(1, active: true), Tab(2), Tab(3)]);
        var one = strip.TabElement(0);
        var three = strip.TabElement(2);

        strip.Show([Tab(3, active: true, "renamed"), Tab(1), Tab(4)]);

        Assert.Equal(3, strip.TabCount);
        Assert.Same(three, strip.TabElement(0));
        Assert.Same(one, strip.TabElement(1));
        Assert.Equal("renamed", strip.LabelText(0));
        Assert.Equal("tab4", strip.LabelText(2));
    }

    [StaFact]
    public void Showing_the_same_tabs_again_touches_nothing()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        strip.Show([Tab(1, active: true), Tab(2)]);
        var header = strip.TabElement(0);
        header.ToolTip = "untouched";

        strip.Show([Tab(1, active: true), Tab(2)]);

        Assert.Same(header, strip.TabElement(0));
        Assert.Equal("untouched", header.ToolTip);
    }

    [StaFact]
    public void A_split_tab_has_the_icon_and_both_names_with_the_first_one_bold()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);

        strip.Show([new TabStripItem(1, "down", "up", "tip", IsActive: true, IsSplit: true), Tab(2)]);

        Assert.True(strip.HasSplitIcon(0));
        Assert.Equal("down | up", strip.LabelText(0));
        var label = Find<TextBlock>(strip.TabElement(0))!;
        Assert.Equal(FontWeights.SemiBold, ((System.Windows.Documents.Run)label.Inlines.FirstInline).FontWeight);
        Assert.False(strip.HasSplitIcon(1));
        Assert.Equal("tab2", strip.LabelText(1));
    }

    [StaFact]
    public void The_close_button_shows_on_the_active_tab_and_on_others_only_under_the_mouse()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        strip.Show([Tab(1, active: true), Tab(2)]);
        TestWindow.DoEvents();
        var width = strip.TabElement(1).ActualWidth;

        Assert.Equal(Visibility.Visible, strip.CloseButton(0).Visibility);
        Assert.Equal(Visibility.Hidden, strip.CloseButton(1).Visibility);
        Assert.Equal("閉じる (Ctrl+F4)", strip.CloseButton(0).ToolTip);
        Assert.Equal("閉じる", strip.CloseButton(1).ToolTip);

        strip.TabElement(1).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        TestWindow.DoEvents();
        Assert.Equal(Visibility.Visible, strip.CloseButton(1).Visibility);
        Assert.Equal(width, strip.TabElement(1).ActualWidth);

        strip.TabElement(1).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
        Assert.Equal(Visibility.Hidden, strip.CloseButton(1).Visibility);
    }

    [StaFact]
    public void A_left_press_on_a_tab_activates_it_and_the_close_button_only_closes()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        var heard = Listen(strip);
        strip.Show([Tab(1, active: true), Tab(2)]);
        TestWindow.DoEvents();

        Press(Find<TextBlock>(strip.TabElement(1))!, MouseButton.Left);
        Assert.Equal(["click 2"], heard);

        heard.Clear();
        Press(strip.CloseButton(1), MouseButton.Left);
        Assert.Empty(heard);
        strip.CloseButton(1).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(["close 2"], heard);
    }

    [StaFact]
    public void A_middle_press_and_release_on_one_tab_closes_it()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        var heard = Listen(strip);
        strip.Show([Tab(1, active: true), Tab(2)]);
        TestWindow.DoEvents();

        Press(strip.TabElement(0), MouseButton.Middle);
        Release(strip.TabElement(1), MouseButton.Middle);
        Assert.Empty(heard);

        Press(strip.TabElement(1), MouseButton.Middle);
        Release(strip.TabElement(1), MouseButton.Middle);
        Assert.Equal(["close 2"], heard);
    }

    [StaFact]
    public void The_plus_button_and_a_double_click_on_the_empty_part_ask_for_a_new_tab()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        var heard = Listen(strip);
        strip.Show([Tab(1, active: true)]);
        TestWindow.DoEvents();

        strip.NewTabButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(["new"], heard);
        Assert.Equal("新しいタブ (Ctrl+T)", strip.NewTabButton.ToolTip);

        heard.Clear();
        Press(strip, MouseButton.Left);
        Assert.Empty(heard);
        Press(strip, MouseButton.Left, clickCount: 2);
        Assert.Equal(["new"], heard);
    }

    [StaFact]
    public void A_double_click_that_started_on_a_tab_or_a_button_opens_nothing()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        var heard = Listen(strip);
        strip.Show([Tab(1, active: true)]);
        TestWindow.DoEvents();

        Press(strip.TabElement(0), MouseButton.Left);
        Press(strip.TabElement(0), MouseButton.Left, clickCount: 2);
        Assert.Equal(["click 1", "click 1"], heard);

        // The first press closed or added a tab, and the empty part is now under the pointer.
        heard.Clear();
        Press(strip.CloseButton(0), MouseButton.Left);
        Press(strip, MouseButton.Left, clickCount: 2);
        Press(strip.NewTabButton, MouseButton.Left);
        Press(strip, MouseButton.Left, clickCount: 2);
        Assert.Empty(heard);
    }

    [StaFact]
    public void The_list_button_stays_at_the_right_end_and_the_plus_button_after_the_last_tab()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip, width: 600, height: 200);
        var heard = Listen(strip);
        strip.Show([Tab(1, active: true), Tab(2)]);
        TestWindow.DoEvents();

        strip.TabListButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(["list"], heard);
        Assert.Equal("タブ一覧 (Ctrl+Shift+T)", strip.TabListButton.ToolTip);

        var last = strip.TabElement(1);
        var tabsEnd = last.TranslatePoint(new Point(last.ActualWidth, 0), strip).X;
        var plus = strip.NewTabButton.TranslatePoint(default, strip).X;
        Assert.InRange(plus - tabsEnd, 0, 8);
        AssertAtRightEnd(strip);

        // The empty part between + and ▾ still opens a tab, and a press on ▾ is not the first half of that.
        heard.Clear();
        Press(strip, MouseButton.Left);
        Press(strip, MouseButton.Left, clickCount: 2);
        Assert.Equal(["new"], heard);
        heard.Clear();
        Press(strip.TabListButton, MouseButton.Left);
        Press(strip, MouseButton.Left, clickCount: 2);
        Assert.Empty(heard);

        strip.Show(Tabs(20, active: 19));
        TestWindow.DoEvents();
        AssertAtRightEnd(strip);
        AssertInView(strip, 19);
        var add = strip.NewTabButton.TranslatePoint(new Point(strip.NewTabButton.ActualWidth, 0), strip).X;
        Assert.True(add <= strip.TabListButton.TranslatePoint(default, strip).X);
    }

    private static void AssertAtRightEnd(TabStrip strip)
    {
        var right = strip.TabListButton.TranslatePoint(new Point(strip.TabListButton.ActualWidth, 0), strip).X;
        Assert.InRange(strip.ActualWidth - right, 0, 8);
        Assert.True(strip.TabListButton.ActualWidth > 0);
    }

    [StaFact]
    public void Nothing_in_the_strip_can_take_the_keyboard()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        strip.Show(Tabs(3, active: 0));
        TestWindow.DoEvents();

        Assert.False(strip.Focusable);
        AssertNotFocusable(strip);
    }

    [StaFact]
    public void The_active_tab_is_scrolled_into_view_and_an_unchanged_one_is_left_alone()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip, width: 600, height: 200);

        strip.Show(Tabs(20, active: 19));
        TestWindow.DoEvents();
        AssertInView(strip, 19);
        Assert.True(strip.ScrollOffset > 0);

        // The + button stays on the strip, however many tabs there are.
        var plus = strip.NewTabButton.TranslatePoint(default, strip).X;
        Assert.InRange(plus, 0, strip.ActualWidth - strip.NewTabButton.ActualWidth);

        strip.Show(Tabs(20, active: 0));
        TestWindow.DoEvents();
        AssertInView(strip, 0);
        Assert.Equal(0, strip.ScrollOffset);

        // Scrolled away by hand, the same tabs do not drag it back.
        Wheel(strip.TabElement(0), -360);
        TestWindow.DoEvents();
        var offset = strip.ScrollOffset;
        Assert.True(offset > 0);
        strip.Show(Tabs(20, active: 0));
        TestWindow.DoEvents();
        Assert.Equal(offset, strip.ScrollOffset);
    }

    [StaFact]
    public void The_wheel_stays_in_the_strip_even_with_nothing_to_scroll()
    {
        var strip = new TabStrip();
        using var host = new TestWindow(strip);
        strip.Show([Tab(1, active: true)]);
        TestWindow.DoEvents();

        Assert.True(Wheel(strip.TabElement(0), -120).Handled);
    }

    private static List<string> Listen(TabStrip strip)
    {
        var heard = new List<string>();
        strip.TabClicked += (_, e) => heard.Add($"click {e.Id}");
        strip.CloseRequested += (_, e) => heard.Add($"close {e.Id}");
        strip.NewTabRequested += (_, _) => heard.Add("new");
        strip.TabListRequested += (_, _) => heard.Add("list");
        return heard;
    }

    private static void Press(UIElement target, MouseButton button, int clickCount = 1)
    {
        // The pair real input raises: the tunnelling event and then the bubbling one.
        foreach (var routedEvent in new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent })
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = routedEvent };
            SetClickCount(e, clickCount);
            target.RaiseEvent(e);
        }
    }

    private static void Release(UIElement target, MouseButton button) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = Mouse.MouseUpEvent });

    private static MouseWheelEventArgs Wheel(UIElement target, int delta)
    {
        var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        target.RaiseEvent(e);
        return e;
    }

    private static void SetClickCount(MouseButtonEventArgs e, int clickCount)
    {
        // No public way to set it (WPF derives it from real click timing); as in InputEventTests.
        var field = Array.Find(
            typeof(MouseButtonEventArgs).GetFields(
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance),
            f => f.Name.Contains("count", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(field);
        field!.SetValue(e, clickCount);
    }

    private static void AssertInView(TabStrip strip, int index)
    {
        var tab = strip.TabElement(index);
        var scroller = Find<ScrollViewer>(strip)!;
        var left = tab.TranslatePoint(default, scroller).X;
        Assert.InRange(left, -0.5, scroller.ActualWidth - tab.ActualWidth + 0.5);
    }

    private static void AssertNotFocusable(DependencyObject node)
    {
        if (node is UIElement element)
        {
            Assert.False(element.Focusable, node.GetType().Name);
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            AssertNotFocusable(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T match)
        {
            return match;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            if (Find<T>(VisualTreeHelper.GetChild(node, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
