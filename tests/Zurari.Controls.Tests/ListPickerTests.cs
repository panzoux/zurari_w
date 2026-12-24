using System.Windows;
using System.Windows.Input;
using Zurari.Controls;

namespace Zurari.Controls.Tests;

/// <summary>The generic jump-list picker (7c): it shows what it is told and reports only what the user did.</summary>
public class ListPickerTests
{
    private static readonly ListPickerItem[] Rows =
    [
        new("ダウンロード", @"C:\Users\u\Downloads"),
        new("nas", @"\\nas\share"),
    ];

    [StaFact]
    public void Shows_the_rows_and_highlight_without_reporting_them_back()
    {
        var picker = new ListPicker();
        using var host = new TestWindow(picker);
        var edits = 0;
        var clicks = 0;
        picker.TextEdited += (_, _) => edits++;
        picker.RowClicked += (_, _) => clicks++;

        picker.Show("ピン", "do", Rows, selected: 1, count: "2 / 2");
        TestWindow.DoEvents();

        Assert.Equal(2, picker.RowCount);
        Assert.Equal(1, picker.SelectedRow);
        Assert.Equal("do", picker.Input.Text);
        Assert.Equal(0, edits);
        Assert.Equal(0, clicks);
    }

    [StaFact]
    public void Typing_is_reported()
    {
        var picker = new ListPicker();
        using var host = new TestWindow(picker);
        picker.Show("ピン", string.Empty, Rows, selected: 0, count: string.Empty);
        string? reported = null;
        picker.TextEdited += (_, e) => reported = e.Text;

        picker.Input.Text = "nas";

        Assert.Equal("nas", reported);
    }

    [StaFact]
    public void The_same_rows_are_not_rebuilt_and_new_ones_are()
    {
        var picker = new ListPicker();
        using var host = new TestWindow(picker);
        picker.Show("ピン", string.Empty, Rows, selected: 0, count: string.Empty);

        picker.Show("ピン", string.Empty, Rows, selected: 1, count: string.Empty);
        Assert.Equal(1, picker.SelectedRow);

        picker.Show("ピン", "x", [], selected: -1, count: "0 / 2");
        Assert.Equal(0, picker.RowCount);
        Assert.Equal(-1, picker.SelectedRow);
    }

    [StaFact]
    public void The_highlight_is_the_cursors_blue_and_the_current_row_grey_until_it_is_highlighted()
    {
        var picker = new ListPicker();
        using var host = new TestWindow(picker);
        ListPickerItem[] rows = [new("1", "a"), new("2", "b", IsCurrent: true), new("3", "c")];

        picker.Show("タブ", string.Empty, rows, selected: 0, count: string.Empty);
        TestWindow.DoEvents();
        Assert.Same(CursorBrushes.Strong, picker.RowElement(0).Background);
        Assert.Same(CursorBrushes.Weak, picker.RowElement(1).Background);
        Assert.NotSame(CursorBrushes.Weak, picker.RowElement(2).Background);

        picker.Show("タブ", string.Empty, rows, selected: 1, count: string.Empty);
        TestWindow.DoEvents();
        Assert.Same(CursorBrushes.Strong, picker.RowElement(1).Background);
    }

    [StaFact]
    public void A_press_and_release_on_one_row_chooses_it_even_when_it_is_already_highlighted()
    {
        var picker = new ListPicker();
        using var host = new TestWindow(picker);
        picker.Show("ピン", string.Empty, Rows, selected: 0, count: string.Empty);
        TestWindow.DoEvents();
        var chosen = new List<int>();
        picker.RowChosen += (_, e) => chosen.Add(e.Index);

        Raise(picker.RowElement(0), UIElement.PreviewMouseLeftButtonDownEvent);
        Assert.Empty(chosen);
        Raise(picker.RowElement(0), UIElement.PreviewMouseLeftButtonUpEvent);
        Assert.Equal([0], chosen);

        // Released on another row, or without a press: not a click.
        Raise(picker.RowElement(0), UIElement.PreviewMouseLeftButtonDownEvent);
        Raise(picker.RowElement(1), UIElement.PreviewMouseLeftButtonUpEvent);
        Raise(picker.RowElement(1), UIElement.PreviewMouseLeftButtonUpEvent);
        Assert.Equal([0], chosen);
    }

    /// <summary>The left-button events are raised as the plain ones they come from, which every element turns into its own.</summary>
    private static void Raise(UIElement target, RoutedEvent leftButtonEvent) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = leftButtonEvent == UIElement.PreviewMouseLeftButtonDownEvent
                ? Mouse.PreviewMouseDownEvent
                : Mouse.PreviewMouseUpEvent,
        });
}
