using Zurari.Controls;

namespace Zurari.Controls.Tests;

/// <summary>The operation report window (7d): it shows what it is told and reports only what the user did.</summary>
public class OperationReportViewTests
{
    private static readonly ReportListItem[] Reports = [new("14:32 移動 2"), new("13:58 削除 1")];

    private static readonly ReportRowItem[] Rows =
    [
        new("a.txt", @"C:\done", "OK", ReportUndoMark.Available, ReportRowTone.Normal),
        new("b.txt", @"C:\done", "失敗", ReportUndoMark.NotApplicable, ReportRowTone.Error),
    ];

    [StaFact]
    public void Shows_reports_rows_highlight_and_detail_without_reporting_them_back()
    {
        var view = new OperationReportView();
        using var host = new TestWindow(view);
        var clicks = 0;
        view.ReportClicked += (_, _) => clicks++;
        view.RowClicked += (_, _) => clicks++;

        view.Show("移動 レポート", "2 件", Reports, 0, Rows, 1, "失敗: 使用中", rowsFocused: true, "←→ 列を移る");
        TestWindow.DoEvents();

        Assert.Equal(2, view.RowCount);
        Assert.Equal(1, view.SelectedRow);
        Assert.Equal(0, view.SelectedReport);
        Assert.Equal("失敗: 使用中", view.DetailText);
        Assert.Equal("←→ 列を移る", view.HelpText);
        Assert.True(view.RowsFocused);
        Assert.Equal(0, clicks);
        Assert.True(view.Focusable);
    }

    [StaFact]
    public void Moving_the_highlight_keeps_the_rows_and_new_rows_replace_them()
    {
        var view = new OperationReportView();
        using var host = new TestWindow(view);
        view.Show("移動 レポート", string.Empty, Reports, 0, Rows, 0, string.Empty, rowsFocused: true, string.Empty);

        view.Show("移動 レポート", string.Empty, Reports, 0, Rows, 1, string.Empty, rowsFocused: false, string.Empty);
        Assert.Equal(1, view.SelectedRow);
        Assert.False(view.RowsFocused);

        // The cursor looks like a column's: strong where the keys are, weak in the other list.
        Assert.Same(CursorBrushes.Strong, view.RowBackground(reports: true, 0));
        Assert.Same(CursorBrushes.Weak, view.RowBackground(reports: false, 1));
        Assert.Same(System.Windows.Media.Brushes.Transparent, view.RowBackground(reports: false, 0));

        view.Show("移動 レポート", string.Empty, Reports, 0, Rows, 1, string.Empty, rowsFocused: true, string.Empty);
        Assert.Same(CursorBrushes.Weak, view.RowBackground(reports: true, 0));
        Assert.Same(CursorBrushes.Strong, view.RowBackground(reports: false, 1));

        view.Show("削除 レポート", string.Empty, Reports, 1, [Rows[0]], 0, string.Empty, rowsFocused: true, string.Empty);
        Assert.Equal(1, view.RowCount);
        Assert.Equal(1, view.SelectedReport);
    }
}
