using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>Undo and redo from the report window (7e): ticks, order, and starting the job.</summary>
public static partial class Transition
{
    private static AppState ReportToggleTick(AppState state)
    {
        if (state.ReportView is not { OnReports: false } view || state.ReportById(view.ReportId) is not { } report)
        {
            return state;
        }

        if (report.Records[view.Cursor].UndoFor(report.Kind) is not UndoAvailability.Available)
        {
            return state;
        }

        var ticked = view.Ticked.Contains(view.Cursor) ? view.Ticked.Remove(view.Cursor) : view.Ticked.Add(view.Cursor);
        return state with { ReportView = view with { Ticked = ticked, Message = null } };
    }

    /// <summary><c>a</c>: ticks every row that can be undone, or clears them when they all are.</summary>
    private static AppState ReportTickAll(AppState state)
    {
        if (state.ReportView is not { } view || state.ReportById(view.ReportId) is not { } report)
        {
            return state;
        }

        var all = ImmutableSortedSet.CreateBuilder<int>();
        for (var i = 0; i < report.Records.Length; i++)
        {
            if (report.Records[i].UndoFor(report.Kind) is UndoAvailability.Available)
            {
                all.Add(i);
            }
        }

        var ticked = view.Ticked.Count == all.Count ? [] : all.ToImmutable();
        return state with { ReportView = view with { Ticked = ticked, Message = null } };
    }

    /// <summary><c>u</c>: asks the Runtime whether the ticked rows can be put back as the disk is now.</summary>
    private static (AppState, IReadOnlyList<Effect>) ReportUndo(AppState state)
    {
        if (state.ReportView is not { Check: null } view || state.ReportById(view.ReportId) is not { } report)
        {
            return (state, NoEffects);
        }

        if (ReversalRefusal(state, report) is { } refusal)
        {
            return (state with { ReportView = view with { Message = refusal } }, NoEffects);
        }

        if (view.Ticked.IsEmpty && view.OnReports)
        {
            return (state with { ReportView = view with { Message = "→ で行へ移って選ぶか、a で全部を選んでから u を押してください" } }, NoEffects);
        }

        var rows = view.Ticked.IsEmpty ? [view.Cursor] : view.Ticked;
        var items = ImmutableArray.CreateBuilder<ReversalItem>(rows.Count);
        foreach (var row in rows)
        {
            if (report.Records[row].UndoFor(report.Kind) is UndoAvailability.Available available)
            {
                items.Add(new ReversalItem(row, available.Reversal, ReversedRecord(report, report.Records[row], available.Reversal)));
            }
        }

        if (items.Count == 0)
        {
            var why = report.IsUndo ? "この行はやり直せません" : "この行は取り消せません";
            return (state with { ReportView = view with { Message = why } }, NoEffects);
        }

        var plan = new ReversalPlan(
            state.NextJobId, report.Id, report.Kind, !report.IsUndo, report.FinishedAt, items.ToImmutable());
        return (
            state with
            {
                NextJobId = state.NextJobId + 1,
                ReportView = view with { Check = new ReversalCheck(plan, []), Message = null },
            },
            [new Effect.CheckReversals(plan)]);
    }

    /// <summary>
    /// Why no row of <paramref name="report"/> can be undone or redone now, or <c>null</c>. Newest
    /// first, like an editor: an undo waits for newer operations that still have something to undo, a
    /// redo for newer undos, and a new operation ends the redos before it.
    /// </summary>
    public static string? ReversalRefusal(AppState state, OperationReport report)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(report);
        foreach (var job in state.Jobs)
        {
            if (job.Reversal is not null)
            {
                return "取り消し・やり直しを実行中です。終わってからもう一度押してください";
            }
        }

        if (report.IsUndo)
        {
            foreach (var newer in state.Reports)
            {
                if (newer.Id > report.Id && newer.ReversalOf is null)
                {
                    return "このあとに別の操作をしたため、やり直せません";
                }
            }
        }

        foreach (var newer in state.Reports)
        {
            if (newer.Id > report.Id && newer.IsUndo == report.IsUndo && newer.HasOpenRows)
            {
                return report.IsUndo
                    ? $"先に新しい取り消し ({newer.FinishedAt:HH\\:mm}) をやり直してください"
                    : $"先に新しい操作 ({newer.FinishedAt:HH\\:mm}) を取り消してください";
            }
        }

        return null;
    }

    /// <summary>The new report's row for reversing <paramref name="record"/>; an undo's carries its redo.</summary>
    private static OperationRecord ReversedRecord(OperationReport report, OperationRecord record, Reversal action)
    {
        switch (action)
        {
            case Reversal.Recycle recycle:
                return new OperationRecord(recycle.Path, null, OperationOutcome.Ok)
                {
                    Redo = report.Kind == OperationKind.NewFolder
                        ? new Reversal.MakeFolder(recycle.Path)
                        : record.Source is { } source ? new Reversal.CopyAgain(source, recycle.Path) : null,
                };
            case Reversal.MoveBack move:
                return new OperationRecord(move.From, move.To, OperationOutcome.Ok)
                {
                    Redo = report.IsUndo ? null : new Reversal.MoveBack(move.To, move.From),
                };
            case Reversal.CopyAgain copy:
                return new OperationRecord(copy.From, copy.To, OperationOutcome.Ok);
            default:
                return new OperationRecord(null, ((Reversal.MakeFolder)action).Path, OperationOutcome.Ok);
        }
    }

    private static (AppState, IReadOnlyList<Effect>) ReversalsChecked(
        AppState state, int jobId, ImmutableArray<ReversalBlock> blocked)
    {
        // Closing the window drops the question; an answer to it then has nothing to answer.
        if (state.ReportView is not { Check: { IsAsking: false } check } view || check.Plan.JobId != jobId)
        {
            return (state, NoEffects);
        }

        if (blocked.IsDefaultOrEmpty)
        {
            return StartReversal(state, check);
        }

        var asking = state with { ReportView = view with { Check = check with { Blocked = blocked } } };
        return (WithRow(asking, check.Plan.ReportId, blocked, (b, _) => b.Row, (b, r) => r with { Refusal = b.Reason }), NoEffects);
    }

    private static (AppState, IReadOnlyList<Effect>) ReversalAnswered(AppState state, bool go)
    {
        if (state.ReportView is not { Check: { IsAsking: true } check } view)
        {
            return (state, NoEffects);
        }

        return go && check.ReadyCount > 0
            ? StartReversal(state, check)
            : (state with { ReportView = view with { Check = null } }, NoEffects);
    }

    private static (AppState, IReadOnlyList<Effect>) StartReversal(AppState state, ReversalCheck check)
    {
        var view = state.ReportView!;

        // Something may have finished while the question was open.
        var refusal = state.ReportById(check.Plan.ReportId) is { } report
            ? ReversalRefusal(state, report)
            : "このレポートはもうありません";
        if (refusal is not null)
        {
            return (state with { ReportView = view with { Check = null, Message = refusal } }, NoEffects);
        }

        var items = ImmutableArray.CreateBuilder<ReversalItem>(check.ReadyCount);
        var sources = ImmutableArray.CreateBuilder<string>(check.ReadyCount);
        foreach (var item in check.Plan.Items)
        {
            var isBlocked = false;
            foreach (var block in check.Blocked)
            {
                isBlocked |= block.Row == item.Row;
            }

            if (!isBlocked)
            {
                items.Add(item);
                sources.Add(item.Record.Source ?? item.Record.Destination ?? string.Empty);
            }
        }

        if (items.Count == 0)
        {
            return (state with { ReportView = view with { Check = null } }, NoEffects);
        }

        var plan = check.Plan with { Items = items.ToImmutable() };
        var job = new Job(plan.JobId, JobKind.Move, sources.ToImmutable(), string.Empty) { Reversal = plan };
        return (
            state with
            {
                Jobs = state.Jobs.Add(job),
                ReportView = view with { Check = null, Ticked = [], Message = null },
            },
            [new Effect.RunReversals(plan)]);
    }

    /// <summary>
    /// Marks the rows an undo or redo handled: done ones 済, failed ones with the reason. A row left
    /// alone by a cancel is as it was.
    /// </summary>
    private static AppState MarkReversed(AppState state, ReversalPlan plan, ImmutableArray<OperationRecord> records) =>
        records.Length != plan.Items.Length
            ? state
            : WithRow(state, plan.ReportId, records, (_, i) => plan.Items[i].Row, (done, row) => done.Outcome switch
            {
                OperationOutcome.Ok => row with { Reversed = true, Refusal = null },
                OperationOutcome.Failed => row with { Refusal = done.Reason ?? "理由不明" },
                _ => row,
            });

    private static AppState WithRow<T>(
        AppState state,
        int reportId,
        ImmutableArray<T> changes,
        Func<T, int, int> rowOf,
        Func<T, OperationRecord, OperationRecord> change)
    {
        for (var i = 0; i < state.Reports.Length; i++)
        {
            if (state.Reports[i].Id != reportId)
            {
                continue;
            }

            var rows = state.Reports[i].Records.ToBuilder();
            for (var c = 0; c < changes.Length; c++)
            {
                var row = rowOf(changes[c], c);
                if (row >= 0 && row < rows.Count)
                {
                    rows[row] = change(changes[c], rows[row]);
                }
            }

            var updated = state.Reports[i] with { Records = rows.ToImmutable() };
            return state with { Reports = state.Reports.SetItem(i, updated) };
        }

        return state;
    }

    /// <summary>
    /// The reports to keep, <paramref name="report"/> first: the latest <see cref="AppState.MaxOperations"/>
    /// operations with the undos and redos since the oldest of them, so that undoing does not push out
    /// the very operations it is working back through.
    /// </summary>
    private static ImmutableArray<OperationReport> KeepLatest(OperationReport report, ImmutableArray<OperationReport> older)
    {
        var kept = ImmutableArray.CreateBuilder<OperationReport>();
        kept.Add(report);
        var operations = report.ReversalOf is null ? 1 : 0;
        foreach (var next in older)
        {
            operations += next.ReversalOf is null ? 1 : 0;
            if (operations > AppState.MaxOperations || kept.Count == AppState.MaxReports)
            {
                break;
            }

            kept.Add(next);
        }

        return kept.ToImmutable();
    }
}
