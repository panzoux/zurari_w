using System.Collections.Immutable;
using Zurari.Core;

namespace Zurari.Core.Tests;

/// <summary>7d: what each row's undo would be, keeping reports, and the report window.</summary>
public class OperationReportTests
{
    private static readonly DateTime At = new(2026, 12, 5, 14, 32, 0);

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

    private static Msg.OperationFinished Finished(OperationKind kind, params OperationRecord[] records) =>
        new(kind, At, [.. records]);

    private static OperationRecord Ok(string? source, string? destination) => new(source, destination, OperationOutcome.Ok);

    // ---- UndoFor -------------------------------------------------------------------------------

    [Fact]
    public void A_copy_is_undone_by_recycling_the_copy_and_a_new_folder_by_recycling_it()
    {
        Assert.Equal(
            new UndoAvailability.Available(new Reversal.Recycle(@"D:\b\x.txt")),
            Ok(@"C:\a\x.txt", @"D:\b\x.txt").UndoFor(OperationKind.Copy));
        Assert.Equal(
            new UndoAvailability.Available(new Reversal.Recycle(@"C:\a\新しいフォルダー")),
            Ok(null, @"C:\a\新しいフォルダー").UndoFor(OperationKind.NewFolder));
    }

    [Theory]
    [InlineData(OperationKind.Move)]
    [InlineData(OperationKind.Rename)]
    public void A_move_or_rename_is_undone_by_moving_it_back(OperationKind kind)
    {
        Assert.Equal(
            new UndoAvailability.Available(new Reversal.MoveBack(@"C:\b\y.txt", @"C:\a\x.txt")),
            Ok(@"C:\a\x.txt", @"C:\b\y.txt").UndoFor(kind));
    }

    [Fact]
    public void Overwriting_or_skipping_inside_blocks_the_undo_with_a_reason()
    {
        var overwrote = Ok(@"C:\a\x.txt", @"C:\b\x.txt") with { Overwrote = true };
        var skipped = Ok(@"C:\a\dir", @"C:\b\dir") with { SkippedInside = 3 };

        Assert.Contains("同名", Assert.IsType<UndoAvailability.Unavailable>(overwrote.UndoFor(OperationKind.Move)).Reason);
        Assert.Contains("3 件", Assert.IsType<UndoAvailability.Unavailable>(skipped.UndoFor(OperationKind.Copy)).Reason);
    }

    [Fact]
    public void A_recycled_delete_is_not_yet_undoable_and_failures_and_purges_never_are()
    {
        Assert.IsType<UndoAvailability.Unavailable>(Ok(@"C:\a\x.txt", null).UndoFor(OperationKind.Delete));
        Assert.IsType<UndoAvailability.NotApplicable>(Ok(@"C:\a\x.txt", null).UndoFor(OperationKind.Purge));
        Assert.IsType<UndoAvailability.NotApplicable>(
            new OperationRecord(@"C:\a\x.txt", @"C:\b\x.txt", OperationOutcome.Failed, "使用中").UndoFor(OperationKind.Copy));
        Assert.IsType<UndoAvailability.NotApplicable>(
            new OperationRecord(@"C:\a\x.txt", @"C:\b\x.txt", OperationOutcome.Skipped).UndoFor(OperationKind.Move));
    }

    // ---- Keeping reports -----------------------------------------------------------------------

    [Fact]
    public void A_finished_operation_becomes_the_newest_report_and_is_logged()
    {
        var (state, effects) = Transition.Apply(Browsing(), Finished(OperationKind.Copy, Ok(@"C:\a\x.txt", @"D:\x.txt")));

        var report = Assert.Single(state.Reports);
        Assert.Equal(1, report.Id);
        Assert.Equal(At, report.FinishedAt);
        Assert.Equal(1, report.UndoableCount);
        Assert.Equal(new Effect.AppendOperationLog(report), Assert.Single(effects));
        Assert.Equal(2, state.NextReportId);
    }

    [Fact]
    public void Nothing_done_is_no_report()
    {
        var (state, effects) = Transition.Apply(Browsing(), new Msg.OperationFinished(OperationKind.Copy, At, []));

        Assert.Empty(state.Reports);
        Assert.Empty(effects);
    }

    [Fact]
    public void Only_the_latest_ten_are_kept_and_a_window_on_a_dropped_one_closes()
    {
        var state = Apply(Browsing(), Finished(OperationKind.Copy, Ok(@"C:\a\0", @"D:\0")));
        state = Apply(state, new Msg.OpenReports(), new Msg.ReportSwitch(5));
        Assert.Equal(1, state.ReportView?.ReportId);

        for (var i = 1; i < AppState.MaxOperations; i++)
        {
            state = Apply(state, Finished(OperationKind.Copy, Ok($@"C:\a\{i}", $@"D:\{i}")));
        }

        Assert.Equal(1, state.ReportView?.ReportId);

        state = Apply(state, Finished(OperationKind.Copy, Ok(@"C:\a\last", @"D:\last")));

        Assert.Equal(AppState.MaxOperations, state.Reports.Length);
        Assert.Equal(11, state.Reports[0].Id);
        Assert.Equal(2, state.Reports[^1].Id);
        Assert.Null(state.ReportView);
    }

    // ---- The window ----------------------------------------------------------------------------

    [Fact]
    public void Nothing_yet_is_a_notice()
    {
        var state = Apply(Browsing(), new Msg.OpenReports());

        Assert.Null(state.ReportView);
        Assert.Contains("操作レポートはまだありません", state.Notice);
    }

    [Fact]
    public void The_window_opens_on_the_newest_and_steps_through_rows_and_reports()
    {
        var state = Apply(
            Browsing(),
            Finished(OperationKind.Delete, Ok(@"C:\a\old.txt", null)),
            Finished(OperationKind.Move, Ok(@"C:\a\1", @"C:\b\1"), Ok(@"C:\a\2", @"C:\b\2")),
            new Msg.OpenReports());

        Assert.Equal(new ReportViewState(state.Focused.Id, 2, 0), state.ReportView);

        state = Apply(state, new Msg.ReportStep(5));
        Assert.Equal(1, state.ReportView?.Cursor);

        state = Apply(state, new Msg.ReportSwitch(1));
        Assert.Equal(new ReportViewState(state.Focused.Id, 1, 0), state.ReportView);

        state = Apply(state, new Msg.ReportSwitch(1), new Msg.ReportSelect(7));
        Assert.Equal(1, state.ReportView?.ReportId);

        state = Apply(state, new Msg.CloseReports());
        Assert.Null(state.ReportView);
    }

    [Fact]
    public void Left_and_right_move_the_keys_between_columns_and_up_down_move_within_the_focused_one()
    {
        var state = Apply(
            Browsing(),
            Finished(OperationKind.Delete, Ok(@"C:\a\old.txt", null)),
            Finished(OperationKind.Move, Ok(@"C:\a\1", @"C:\b\1"), Ok(@"C:\a\2", @"C:\b\2")),
            new Msg.OpenReports());
        Assert.False(state.ReportView?.OnReports);

        state = Apply(state, new Msg.ReportMove(1));
        Assert.Equal(1, state.ReportView?.Cursor);

        state = Apply(state, new Msg.ReportFocus(Reports: true), new Msg.ReportMove(1));
        Assert.True(state.ReportView?.OnReports);
        Assert.Equal(1, state.ReportView?.ReportId);
        Assert.Equal(0, state.ReportView?.Cursor);

        // Enter on the list goes into the report, like → - it does not jump.
        var (entered, effects) = Transition.Apply(state, new Msg.ReportConfirm());
        Assert.Empty(effects);
        Assert.False(entered.ReportView?.OnReports);
        Assert.Equal(1, entered.ReportView?.ReportId);

        Assert.Same(entered, Transition.Apply(entered, new Msg.ReportFocus(Reports: false)).State);
        var closed = Browsing();
        Assert.Same(closed, Transition.Apply(closed, new Msg.ReportFocus(Reports: true)).State);
    }

    [Fact]
    public void Enter_jumps_to_where_the_item_is_now()
    {
        var state = Apply(
            Browsing(),
            Finished(OperationKind.Move, Ok(@"C:\a\x.txt", @"C:\b\x.txt"), new OperationRecord(@"C:\a\y.txt", @"C:\b\y.txt", OperationOutcome.Failed, "使用中")),
            new Msg.OpenReports());

        var (closed, effects) = Transition.Apply(state, new Msg.ReportConfirm());
        Assert.Null(closed.ReportView);
        Assert.Equal(new Effect.ResolveJump(state.Focused.Id, @"C:\b\x.txt", null), Assert.Single(effects));

        var failed = Transition.Apply(Apply(state, new Msg.ReportStep(1)), new Msg.ReportConfirm()).Effects;
        Assert.Equal(new Effect.ResolveJump(state.Focused.Id, @"C:\a\y.txt", null), Assert.Single(failed));
    }

    [Fact]
    public void Enter_on_a_deleted_item_goes_to_the_folder_it_was_in()
    {
        Assert.Equal(@"C:\a", Transition.ReportTarget(OperationKind.Delete, Ok(@"C:\a\x.txt", null)));
        Assert.Equal(@"C:\a\new", Transition.ReportTarget(OperationKind.NewFolder, Ok(null, @"C:\a\new")));
    }

    [Fact]
    public void The_window_does_not_open_over_another_overlay_and_blocks_them()
    {
        var state = Apply(Browsing(), Finished(OperationKind.Copy, Ok(@"C:\a\x.txt", @"D:\x.txt")));

        var addressing = Apply(state, new Msg.BeginAddress(), new Msg.OpenReports());
        Assert.Null(addressing.ReportView);

        var viewing = Apply(state, new Msg.OpenReports(), new Msg.BeginAddress(), new Msg.OpenPicker(PickerKind.History), new Msg.BeginSearch());
        Assert.NotNull(viewing.ReportView);
        Assert.Null(viewing.Address);
        Assert.Null(viewing.Picker);
        Assert.Equal(InputMode.Normal, viewing.InputMode);
    }

    [Fact]
    public void Reports_are_kept_with_ids_newest_first()
    {
        var state = Apply(
            Browsing(),
            Finished(OperationKind.Rename, Ok(@"C:\a\x", @"C:\a\y")),
            Finished(OperationKind.Purge, Ok(@"C:\a\y", null)));

        Assert.Equal(ImmutableArray.Create(2, 1), [state.Reports[0].Id, state.Reports[1].Id]);
        Assert.Equal(0, state.Reports[0].UndoableCount);
    }
}
