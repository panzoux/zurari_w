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

    [StaFact]
    public void Ticks_are_drawn_without_rebuilding_and_only_on_rows_that_can_be_undone()
    {
        var view = new OperationReportView();
        using var host = new TestWindow(view);
        ReportRowItem[] rows = [Rows[0], Rows[0], Rows[1], Rows[0] with { Undo = ReportUndoMark.Done, Tone = ReportRowTone.Dim }];
        view.Show("移動 レポート", string.Empty, Reports, 0, rows, 0, string.Empty, rowsFocused: true, string.Empty);
        Assert.StartsWith("☐|", view.RowText(1));
        Assert.StartsWith("|", view.RowText(2));
        Assert.EndsWith("|済", view.RowText(3));

        view.Show(
            "移動 レポート", string.Empty, Reports, 0, rows, 0, string.Empty, rowsFocused: true, string.Empty,
            new HashSet<int> { 0, 1 }, "やり直し");
        Assert.StartsWith("☑|", view.RowText(0));
        Assert.StartsWith("☑|", view.RowText(1));
        Assert.Equal("やり直し", view.UndoHeading);

        // The cursor's colour wins; another ticked row has the main window's marked colour.
        Assert.Same(CursorBrushes.Strong, view.RowBackground(reports: false, 0));
        Assert.Equal("#FFCCE8FF", view.RowBackground(reports: false, 1)!.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [StaFact]
    public void The_undo_question_offers_to_go_on_only_when_something_is_left()
    {
        var dialog = new ReversalDialog();
        using var host = new TestWindow(dialog);
        dialog.Show("取り消し: 移動  1 件は戻せません", "b.txt  同名", canGo: false, "N / Esc 閉じる");
        Assert.False(dialog.CanGo);
        Assert.Contains("b.txt  同名", dialog.ShownText);

        dialog.Show("取り消し: 移動", "b.txt  同名", canGo: true, "Y");
        Assert.True(dialog.CanGo);
    }
}
