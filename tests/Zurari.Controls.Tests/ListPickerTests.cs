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
}
