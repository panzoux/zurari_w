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
        Assert.Equal(new Msg.ReportToggleTick(), KeyMap.ResolveReportKey(Key.Space, ModifierKeys.None));
        Assert.Equal(new Msg.ReportTickAll(), KeyMap.ResolveReportKey(Key.A, ModifierKeys.None));
        Assert.Equal(new Msg.ReportUndo(), KeyMap.ResolveReportKey(Key.U, ModifierKeys.None));
        Assert.Equal(new Msg.ReversalAnswered(Go: true), KeyMap.ResolveReversalKey(Key.Y, ModifierKeys.None));
        Assert.Equal(new Msg.ReversalAnswered(Go: false), KeyMap.ResolveReversalKey(Key.N, ModifierKeys.None));
        Assert.Equal(new Msg.ReversalAnswered(Go: false), KeyMap.ResolveReversalKey(Key.Escape, ModifierKeys.None));
        Assert.Null(KeyMap.ResolveReversalKey(Key.U, ModifierKeys.None));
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
        Assert.Equal(StateProjection.ReportHelp(isUndo: false), StateProjection.ProjectStatusBar(WithMoveReport()).Hints);
        Assert.Null(StateProjection.ProjectReport(Browsing()));
    }

    private static AppState Undone()
    {
        var state = Apply(WithMoveReport(), new Msg.ReportUndo());
        var plan = state.ReportView!.Check!.Plan;
        return Apply(
            state,
            new Msg.ReversalsChecked(plan.JobId, []),
            new Msg.OperationFinished(plan.Kind, new DateTime(2026, 12, 5, 14, 33, 0), [plan.Items[0].Record], plan),
            new Msg.JobCompleted(plan.JobId, 0, []));
    }

    [Fact]
    public void An_undone_row_is_grey_and_done_and_the_undo_has_its_own_report_and_log_lines()
    {
        var state = Undone();
        var original = StateProjection.ProjectReport(state)!;
        Assert.Equal(new ReportRowItem("report.pdf", @"C:\done", "OK", ReportUndoMark.Done, ReportRowTone.Dim), original.Rows[0]);
        Assert.Contains("取り消し済み", original.Detail);
        Assert.Equal("14:33 取り消し: 移動 1", original.Reports[0].Label);
        Assert.Equal("取消", original.UndoColumn);

        var undo = StateProjection.ProjectReport(Apply(state, new Msg.ReportSwitch(-1)))!;
        Assert.Equal("取り消し: 移動 レポート", undo.Title);
        Assert.Contains("やり直せる 1", undo.Counts);
        Assert.Equal("やり直し", undo.UndoColumn);
        Assert.Contains("u やり直す", undo.Help);
        Assert.Contains("もう一度移動します", undo.Detail);

        var log = StateProjection.ProjectTaskLog(state);
        Assert.Equal("14:33   戻す report.pdf", log[^2].Text);
        Assert.Equal(@"14:33 取り消し: 移動 1 件 → C:\in  完了", log[^1].Text);
    }

    [Fact]
    public void Blocked_rows_are_named_with_their_reason_and_the_hints_are_the_questions()
    {
        var state = Apply(WithMoveReport(), new Msg.ReportUndo());
        Assert.Null(StateProjection.ProjectReversal(state));

        var asking = Apply(
            state, new Msg.ReversalsChecked(state.ReportView!.Check!.Plan.JobId, [new ReversalBlock(0, "項目がなくなっています")]));
        var question = StateProjection.ProjectReversal(asking)!;
        Assert.Equal("取り消し: 移動  1 件は戻せません", question.Heading);
        Assert.Equal("report.pdf  項目がなくなっています", question.Reasons);
        Assert.False(question.CanGo);
        Assert.Equal(question.Help, StateProjection.ProjectStatusBar(asking).Hints);
    }

    [Fact]
    public void A_running_undo_is_a_row_in_the_task_panel()
    {
        var state = Apply(WithMoveReport(), new Msg.ReportUndo());
        var jobId = state.ReportView!.Check!.Plan.JobId;
        state = Apply(state, new Msg.ReversalsChecked(jobId, []), new Msg.JobProgress(jobId, 0, 1, 0, 0, "report.pdf"));

        var job = Assert.Single(StateProjection.ProjectJobs(state));
        Assert.Equal("取り消し: 移動 (1件)", job.Description);
        Assert.Equal("report.pdf — 0/1", job.Detail);
        Assert.True(job.IsRunning);
    }

    [Fact]
    public void Ticks_are_counted_and_why_u_did_nothing_is_in_the_detail_line()
    {
        var ticked = StateProjection.ProjectReport(Apply(WithMoveReport(), new Msg.ReportTickAll()))!;
        Assert.EndsWith("選択 1", ticked.Counts);

        var refused = StateProjection.ProjectReport(Apply(WithMoveReport(), new Msg.ReportStep(1), new Msg.ReportUndo()))!;
        Assert.Equal("この行は取り消せません", refused.Detail);
    }

    [Fact]
    public void The_window_has_a_key_line_and_marks_the_column_with_the_keys()
    {
        var vm = StateProjection.ProjectReport(WithMoveReport())!;
        Assert.True(vm.RowsFocused);
        Assert.Contains("←→", vm.Help);

        Assert.False(StateProjection.ProjectReport(Apply(WithMoveReport(), new Msg.ReportFocus(Reports: true)))!.RowsFocused);
    }
}
