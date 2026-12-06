using System.Windows.Input;
using Zurari.App;
using Zurari.Core;
using ReportListItem = Zurari.Controls.ReportListItem;
using ReportRowItem = Zurari.Controls.ReportRowItem;
using ReportRowTone = Zurari.Controls.ReportRowTone;
using ReportUndoMark = Zurari.Controls.ReportUndoMark;

namespace Zurari.App.Tests;

/// <summary>7d: Shift+L, the report window's keys, and what it shows.</summary>
public class OperationReportProjectionTests
{
    private static AppState Browsing() => AppState.SinglePane(
        [new Column(new Location.RealDirectory(@"C:\in"), [new Entry("a.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded)],
        focusedColumn: 0);

    private static AppState Apply(AppState state, params Msg[] msgs)
    {
        foreach (var msg in msgs)
        {
            state = Transition.Apply(state, msg).State;
        }

        return state;
    }

    private static AppState WithMoveReport() => Apply(
        Browsing(),
        new Msg.OperationFinished(
            OperationKind.Delete, new DateTime(2026, 12, 5, 13, 58, 0), [new OperationRecord(@"C:\in\old.txt", null, OperationOutcome.Ok)]),
        new Msg.OperationFinished(
            OperationKind.Move,
            new DateTime(2026, 12, 5, 14, 32, 0),
            [
                new OperationRecord(@"C:\in\report.pdf", @"C:\done\report.pdf", OperationOutcome.Ok),
                new OperationRecord(@"C:\in\memo.txt", @"C:\done\memo.txt", OperationOutcome.Ok, Overwrote: true),
                new OperationRecord(@"C:\in\locked.docx", @"C:\done\locked.docx", OperationOutcome.Failed, "使用中です"),
                new OperationRecord(@"C:\in\dup.txt", @"C:\done\dup.txt", OperationOutcome.Skipped, "同名の項目があったため飛ばしました"),
            ]),
        new Msg.OpenReports());

    [Fact]
    public void Shift_L_opens_the_reports_and_the_window_owns_its_keys()
    {
        Assert.Equal(new Msg.OpenReports(), KeyMap.ResolveNormal(Key.L, ModifierKeys.Shift, Browsing()));
        Assert.Equal(new Msg.ReportMove(1), KeyMap.ResolveReportKey(Key.Down, ModifierKeys.None));
        Assert.Equal(new Msg.ReportMove(-10), KeyMap.ResolveReportKey(Key.PageUp, ModifierKeys.None));
        Assert.Equal(new Msg.ReportFocus(Reports: true), KeyMap.ResolveReportKey(Key.Left, ModifierKeys.None));
        Assert.Equal(new Msg.ReportFocus(Reports: false), KeyMap.ResolveReportKey(Key.Right, ModifierKeys.None));
        Assert.Null(KeyMap.ResolveReportKey(Key.Down, ModifierKeys.Shift));
        Assert.Equal(new Msg.ReportConfirm(), KeyMap.ResolveReportKey(Key.Enter, ModifierKeys.None));
        Assert.Equal(new Msg.CloseReports(), KeyMap.ResolveReportKey(Key.Escape, ModifierKeys.None));
        Assert.Null(KeyMap.ResolveReportKey(Key.U, ModifierKeys.None));
    }

    [Fact]
    public void The_window_lists_reports_newest_first_and_the_rows_with_result_and_undo()
    {
        var vm = StateProjection.ProjectReport(WithMoveReport());

        Assert.NotNull(vm);
        Assert.Equal("移動 レポート", vm.Title);
        Assert.Equal("12-05 14:32  4 件  取り消せる 1", vm.Counts);
        Assert.Equal([new ReportListItem("14:32 移動 4"), new ReportListItem("13:58 削除 1")], vm.Reports);
        Assert.Equal(0, vm.SelectedReport);
        Assert.Equal(
            [
                new ReportRowItem("report.pdf", @"C:\done", "OK", ReportUndoMark.Available, ReportRowTone.Normal),
                new ReportRowItem("memo.txt", @"C:\done", "OK", ReportUndoMark.Unavailable, ReportRowTone.Normal),
                new ReportRowItem("locked.docx", @"C:\done", "失敗", ReportUndoMark.NotApplicable, ReportRowTone.Error),
                new ReportRowItem("dup.txt", @"C:\done", "スキップ", ReportUndoMark.NotApplicable, ReportRowTone.Dim),
            ],
            vm.Rows);
        Assert.Contains(@"C:\in\report.pdf → C:\done\report.pdf", vm.Detail);
        Assert.Contains("元の場所へ戻します", vm.Detail);
    }

    [Fact]
    public void The_detail_says_why_a_row_failed_or_cannot_be_undone()
    {
        var state = WithMoveReport();

        Assert.Contains("取り消せません", StateProjection.ProjectReport(Apply(state, new Msg.ReportStep(1)))!.Detail);
        Assert.Contains("失敗: 使用中です", StateProjection.ProjectReport(Apply(state, new Msg.ReportStep(2)))!.Detail);

        var deleted = StateProjection.ProjectReport(Apply(state, new Msg.ReportSwitch(1)))!;
        Assert.Equal("ごみ箱", deleted.Rows[0].Destination);
        Assert.Contains("ごみ箱から戻してください", deleted.Detail);
    }

    [Fact]
    public void Hints_mention_Shift_L_and_change_while_the_window_is_open()
    {
        Assert.Contains("Shift+L 操作レポート", StateProjection.ProjectStatusBar(Browsing()).Hints);
        Assert.Equal(StateProjection.ReportHelp, StateProjection.ProjectStatusBar(WithMoveReport()).Hints);
        Assert.Null(StateProjection.ProjectReport(Browsing()));
    }

    [Fact]
    public void The_window_has_a_key_line_and_marks_the_column_with_the_keys()
    {
        var vm = StateProjection.ProjectReport(WithMoveReport())!;
        Assert.True(vm.RowsFocused);
        Assert.Contains("←→", vm.Help);

        Assert.False(StateProjection.ProjectReport(Apply(WithMoveReport(), new Msg.ReportFocus(Reports: true)))!.RowsFocused);
    }

    private static AppState WithJob(JobStatus status) =>
        Browsing() with { Jobs = [new Job(7, JobKind.Copy, [@"C:\in\a.txt"], @"C:\out", status)] };

    [Fact]
    public void A_conflict_answers_to_Alt_O_S_C_and_says_so()
    {
        var waiting = WithJob(JobStatus.WaitingConflict);

        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Overwrite), KeyMap.ResolveNormal(Key.O, ModifierKeys.Alt, waiting));
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Skip), KeyMap.ResolveNormal(Key.S, ModifierKeys.Alt, waiting));
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Cancel), KeyMap.ResolveNormal(Key.C, ModifierKeys.Alt, waiting));
        Assert.Contains("Alt+O 上書き", StateProjection.ProjectStatusBar(waiting).Hints);

        // Plain keys keep their own meaning even while a job waits.
        Assert.Equal(new Msg.EnterSortMode(), KeyMap.ResolveNormal(Key.S, ModifierKeys.None, waiting));
        Assert.IsNotType<Msg.JobConflictResolved>(KeyMap.ResolveNormal(Key.O, ModifierKeys.None, waiting));
        Assert.IsNotType<Msg.JobConflictResolved>(KeyMap.ResolveNormal(Key.Escape, ModifierKeys.None, waiting));
    }

    [Fact]
    public void Alt_X_closes_a_finished_job_and_only_then()
    {
        Assert.Equal(new Msg.JobDismissed(7), KeyMap.ResolveNormal(Key.X, ModifierKeys.Alt, WithJob(JobStatus.Completed)));
        Assert.Equal(new Msg.JobDismissed(7), KeyMap.ResolveNormal(Key.X, ModifierKeys.Alt, WithJob(JobStatus.Failed)));
        Assert.Null(KeyMap.ResolveNormal(Key.X, ModifierKeys.Alt, WithJob(JobStatus.Running)));
        Assert.Null(KeyMap.ResolveNormal(Key.X, ModifierKeys.Alt, Browsing()));
        Assert.Null(KeyMap.ResolveNormal(Key.X, ModifierKeys.None, WithJob(JobStatus.Completed)));
        Assert.StartsWith("Alt+X ジョブを閉じる", StateProjection.ProjectStatusBar(WithJob(JobStatus.Completed)).Hints);
    }
}
