using System.Collections.Immutable;
using Zurari.Core;

namespace Zurari.Core.Tests;

/// <summary>7e: ticking rows, the order of undos and redos, the pre-flight question, and what each report says.</summary>
public class ReversalTests
{
    private static readonly DateTime At = new(2026, 12, 24, 10, 32, 0);

    private static AppState Browsing() => AppState.SinglePane(
        [new Column(new Location.RealDirectory(@"C:\a"), [new Entry("x.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded)],
        focusedColumn: 0);

    private static AppState Apply(AppState state, params Msg[] msgs)
    {
        foreach (var msg in msgs)
        {
            state = Transition.Apply(state, msg).State;
            Assert.Empty(state.CheckInvariants());
        }

        return state;
    }

    private static OperationRecord Ok(string? source, string? destination) => new(source, destination, OperationOutcome.Ok);

    private static Msg.OperationFinished Finished(OperationKind kind, params OperationRecord[] records) => new(kind, At, [.. records]);

    private static Msg.OperationFinished Moved(params string[] names) =>
        Finished(OperationKind.Move, Array.ConvertAll(names, n => Ok($@"C:\a\{n}", $@"C:\b\{n}")));

    /// <summary>Presses u, answers the check with nothing blocked, and returns the plan that runs.</summary>
    private static ReversalPlan Start(ref AppState state)
    {
        var (asked, effects) = Transition.Apply(state, new Msg.ReportUndo());
        var check = Assert.IsType<Effect.CheckReversals>(Assert.Single(effects));
        var (running, run) = Transition.Apply(asked, new Msg.ReversalsChecked(check.Plan.JobId, []));
        Assert.Empty(running.CheckInvariants());
        state = running;
        return Assert.IsType<Effect.RunReversals>(Assert.Single(run)).Plan;
    }

    /// <summary>As the executor ends a plan, every row done.</summary>
    private static AppState Finish(AppState state, ReversalPlan plan)
    {
        var rows = ImmutableArray.CreateBuilder<OperationRecord>();
        foreach (var item in plan.Items)
        {
            rows.Add(item.Record);
        }

        return Apply(state, new Msg.OperationFinished(plan.Kind, At, rows.ToImmutable(), plan), new Msg.JobCompleted(plan.JobId, 0, []));
    }

    private static AppState Show(AppState state, int reportId)
    {
        state = Apply(state, new Msg.CloseReports(), new Msg.OpenReports());
        for (var i = 0; i < state.Reports.Length; i++)
        {
            if (state.Reports[i].Id == reportId)
            {
                return Apply(state, new Msg.ReportSwitch(i));
            }
        }

        throw new InvalidOperationException($"No report {reportId}.");
    }

    private static AppState UndoAll(AppState state, int reportId)
    {
        state = Apply(Show(state, reportId), new Msg.ReportTickAll());
        var plan = Start(ref state);
        return Finish(state, plan);
    }

    [Fact]
    public void Space_ticks_only_rows_that_can_be_undone_and_a_ticks_all_of_them_then_none()
    {
        var state = Apply(
            Browsing(),
            Finished(OperationKind.Move, Ok(@"C:\a\1", @"C:\b\1"), Ok(@"C:\a\2", @"C:\b\2") with { Overwrote = true }, Ok(@"C:\a\3", @"C:\b\3")),
            new Msg.OpenReports(),
            new Msg.ReportToggleTick());
        Assert.Equal([0], state.ReportView!.Ticked);

        state = Apply(state, new Msg.ReportMove(1), new Msg.ReportToggleTick());
        Assert.Equal([0], state.ReportView!.Ticked);

        state = Apply(state, new Msg.ReportTickAll());
        Assert.Equal([0, 2], state.ReportView!.Ticked);

        state = Apply(state, new Msg.ReportTickAll());
        Assert.Empty(state.ReportView!.Ticked);
    }

    [Fact]
    public void U_with_nothing_ticked_undoes_the_highlighted_row_and_the_row_reads_done()
    {
        var state = Apply(Browsing(), Moved("1", "2"), new Msg.OpenReports(), new Msg.ReportMove(1));
        var plan = Start(ref state);

        var item = Assert.Single(plan.Items);
        Assert.Equal(1, item.Row);
        Assert.Equal(new Reversal.MoveBack(@"C:\b\2", @"C:\a\2"), item.Action);
        Assert.Equal(plan, Assert.Single(state.Jobs).Reversal);

        state = Finish(state, plan);
        Assert.Empty(state.Jobs);
        Assert.IsType<UndoAvailability.Reversed>(state.Reports[1].Records[1].UndoFor(OperationKind.Move));
        Assert.Equal(1, state.Reports[1].UndoableCount);
        Assert.True(state.Reports[0].IsUndo);
        Assert.Equal(1, state.Reports[0].ReversalOf);
        Assert.Equal(1, state.ReportView?.ReportId);
    }

    [Theory]
    [InlineData(OperationKind.Copy)]
    [InlineData(OperationKind.Move)]
    [InlineData(OperationKind.Rename)]
    [InlineData(OperationKind.NewFolder)]
    public void Undo_redo_and_undo_again_come_back_to_the_same_action(OperationKind kind)
    {
        var original = kind == OperationKind.NewFolder ? Ok(null, @"C:\b\x") : Ok(@"C:\a\x", @"C:\b\x");
        var state = Apply(Browsing(), Finished(kind, original), new Msg.OpenReports());

        var undo = Start(ref state);
        state = Show(Finish(state, undo), 2);
        var redo = Start(ref state);
        Assert.False(redo.IsUndo);
        Reversal expected = kind switch
        {
            OperationKind.Copy => new Reversal.CopyAgain(@"C:\a\x", @"C:\b\x"),
            OperationKind.NewFolder => new Reversal.MakeFolder(@"C:\b\x"),
            _ => new Reversal.MoveBack(@"C:\a\x", @"C:\b\x"),
        };
        Assert.Equal(expected, redo.Items[0].Action);
        Assert.Equal(original, redo.Items[0].Record);

        state = Show(Finish(state, redo), 3);
        Assert.False(state.Reports[0].IsUndo);
        Assert.Equal(undo.Items[0].Action, Start(ref state).Items[0].Action);
    }

    [Fact]
    public void Operations_are_undone_newest_first_all_the_way_back_and_redone_the_other_way()
    {
        var state = Apply(Browsing(), Moved("1"), Moved("2"), new Msg.OpenReports(), new Msg.ReportSwitch(1));

        var (refused, effects) = Transition.Apply(state, new Msg.ReportUndo());
        Assert.Empty(effects);
        Assert.Contains("先に新しい操作", refused.ReportView?.Message);

        state = UndoAll(state, 2);
        state = UndoAll(state, 1);
        Assert.Equal(4, state.Reports.Length);

        // Undone 2 then 1, so 1 (report 4) is done again first.
        Assert.Contains("先に新しい取り消し", Transition.ReversalRefusal(state, state.ReportById(3)!));
        state = UndoAll(state, 4);
        state = UndoAll(state, 3);
        Assert.Null(Transition.ReversalRefusal(state, state.Reports[0]));
    }

    [Fact]
    public void A_new_operation_ends_the_redo_but_not_the_undo()
    {
        var state = UndoAll(Apply(Browsing(), Moved("1"), Moved("2")), 2);
        state = Apply(state, Moved("3"));

        Assert.Contains("別の操作", Transition.ReversalRefusal(state, state.ReportById(3)!));
        state = UndoAll(state, 4);
        Assert.Null(Transition.ReversalRefusal(state, state.ReportById(1)!));
    }

    [Fact]
    public void Blocked_rows_are_asked_about_and_only_the_rest_run()
    {
        var state = Apply(Browsing(), Moved("1", "2"), new Msg.OpenReports(), new Msg.ReportTickAll(), new Msg.ReportUndo());
        var jobId = state.ReportView!.Check!.Plan.JobId;
        state = Apply(state, new Msg.ReversalsChecked(jobId, [new ReversalBlock(0, "同名")]));
        Assert.True(state.ReportView!.Check!.IsAsking);
        Assert.Empty(state.Jobs);

        Assert.Empty(Apply(state, new Msg.ReversalAnswered(Go: false)).Jobs);

        var (running, effects) = Transition.Apply(state, new Msg.ReversalAnswered(Go: true));
        var plan = Assert.IsType<Effect.RunReversals>(Assert.Single(effects)).Plan;
        Assert.Equal(1, Assert.Single(plan.Items).Row);
        Assert.Null(running.ReportView?.Check);
    }

    [Fact]
    public void A_refused_row_can_be_tried_again_but_no_longer_holds_up_older_operations()
    {
        var state = Apply(Browsing(), Moved("1"), Moved("2"), new Msg.OpenReports(), new Msg.ReportUndo());
        state = Apply(state, new Msg.ReversalsChecked(state.ReportView!.Check!.Plan.JobId, [new ReversalBlock(0, "なくなっています")]));

        // Nothing is left to go ahead, so 続行 does nothing either.
        var (answered, effects) = Transition.Apply(state, new Msg.ReversalAnswered(Go: true));
        Assert.Empty(effects);
        Assert.Null(answered.ReportView?.Check);
        Assert.Equal("なくなっています", answered.Reports[0].Records[0].Refusal);
        Assert.Null(Transition.ReversalRefusal(answered, answered.Reports[1]));
        Assert.Null(Transition.ReversalRefusal(answered, answered.Reports[0]));
    }

    [Fact]
    public void Failed_rows_stay_undoable_and_rows_a_cancel_did_not_reach_are_untouched()
    {
        var state = Apply(Browsing(), Moved("1", "2", "3"), new Msg.OpenReports(), new Msg.ReportTickAll());
        var plan = Start(ref state);
        state = Apply(state, new Msg.OperationFinished(
            plan.Kind,
            At,
            [
                plan.Items[0].Record,
                plan.Items[1].Record with { Outcome = OperationOutcome.Failed, Reason = "使用中" },
                plan.Items[2].Record with { Outcome = OperationOutcome.Skipped, Reason = "中止" },
            ],
            plan));

        var rows = state.ReportById(1)!.Records;
        Assert.True(rows[0].Reversed);
        Assert.Equal("使用中", rows[1].Refusal);
        Assert.Equal(new OperationRecord(@"C:\a\3", @"C:\b\3", OperationOutcome.Ok), rows[2]);
        Assert.Equal(1, state.Reports[0].UndoableCount);
    }

    [Fact]
    public void Closing_the_window_drops_the_check_and_only_one_undo_runs_at_a_time()
    {
        var state = Apply(Browsing(), Moved("1", "2"), new Msg.OpenReports(), new Msg.ReportUndo());
        var jobId = state.ReportView!.Check!.Plan.JobId;
        var closed = Apply(state, new Msg.CloseReports(), new Msg.ReversalsChecked(jobId, []));
        Assert.Empty(closed.Jobs);

        state = Apply(state, new Msg.ReversalsChecked(jobId, []), new Msg.ReportMove(1), new Msg.ReportUndo());
        Assert.Contains("実行中", state.ReportView?.Message);
        Assert.Single(state.Jobs);
    }

    [Fact]
    public void Cancelling_goes_to_whoever_runs_it()
    {
        var moving = Apply(Browsing(), Moved("1"), new Msg.OpenReports());
        var move = Start(ref moving);
        Assert.Equal([new Effect.CancelJob(move.JobId)], Transition.Apply(moving, new Msg.JobCancelRequested(move.JobId)).Effects);

        var copying = Apply(Browsing(), Finished(OperationKind.Copy, Ok(@"C:\a\1", @"C:\b\1")), new Msg.OpenReports());
        var copy = Start(ref copying);
        Assert.True(copy.Recycles);
        Assert.Equal([new Effect.CancelRecycle(copy.JobId)], Transition.Apply(copying, new Msg.JobCancelRequested(copy.JobId)).Effects);
    }

    [Fact]
    public void Undoing_does_not_push_out_the_operations_still_to_be_undone()
    {
        var state = Browsing();
        for (var i = 1; i <= AppState.MaxOperations; i++)
        {
            state = Apply(state, Moved($"{i}"));
        }

        for (var id = AppState.MaxOperations; id >= 1; id--)
        {
            state = UndoAll(state, id);
        }

        Assert.Equal(2 * AppState.MaxOperations, state.Reports.Length);
    }

    [Fact]
    public void A_folder_merged_into_one_that_was_there_cannot_be_undone()
    {
        var merged = Ok(@"C:\a\dir", @"C:\b\dir") with { Merged = true };

        Assert.Contains("混ざった", Assert.IsType<UndoAvailability.Unavailable>(merged.UndoFor(OperationKind.Copy)).Reason);
    }

    [Fact]
    public void U_on_the_list_of_reports_needs_ticks()
    {
        var state = Apply(Browsing(), Moved("1"), new Msg.OpenReports(), new Msg.ReportFocus(Reports: true));

        Assert.Empty(Transition.Apply(state, new Msg.ReportUndo()).Effects);
        Assert.Single(Transition.Apply(Apply(state, new Msg.ReportTickAll()), new Msg.ReportUndo()).Effects);
    }
}
