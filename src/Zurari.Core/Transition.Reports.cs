using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>Operation reports (7d): keeping them, and the report window (Shift+L).</summary>
public static partial class Transition
{
    private static (AppState, IReadOnlyList<Effect>) OperationFinished(
        AppState state, OperationKind kind, DateTime finishedAt, ImmutableArray<OperationRecord> records)
    {
        if (records.IsDefaultOrEmpty)
        {
            return (state, NoEffects);
        }

        var report = new OperationReport(state.NextReportId, kind, finishedAt, records);
        var kept = ImmutableArray.CreateBuilder<OperationReport>(Math.Min(state.Reports.Length + 1, AppState.MaxReports));
        kept.Add(report);
        foreach (var older in state.Reports)
        {
            if (kept.Count == AppState.MaxReports)
            {
                break;
            }

            kept.Add(older);
        }

        var next = state with { Reports = kept.ToImmutable(), NextReportId = state.NextReportId + 1 };

        // The window stays on what it shows, unless that report just fell off the end.
        if (next.ReportView is { } view && next.ReportById(view.ReportId) is null)
        {
            next = next with { ReportView = null };
        }

        return (next, [new Effect.AppendOperationLog(report)]);
    }

    private static AppState OpenReports(AppState state)
    {
        if (!CanOpenOverlay(state))
        {
            return state;
        }

        if (state.Reports.IsEmpty)
        {
            return state with { Notice = "操作レポートはまだありません (コピー・移動・削除・名前変更・新規フォルダーで作られます)" };
        }

        return LeaveSortMode(state) with { ReportView = new ReportViewState(state.Focused.Id, state.Reports[0].Id, 0) };
    }

    private static AppState ReportStep(AppState state, int delta)
    {
        if (state.ReportView is not { } view || state.ReportById(view.ReportId) is not { } report)
        {
            return state;
        }

        var cursor = Math.Clamp(view.Cursor + delta, 0, report.Records.Length - 1);
        return cursor == view.Cursor ? state : state with { ReportView = view with { Cursor = cursor } };
    }

    private static AppState ReportSwitch(AppState state, int delta)
    {
        if (state.ReportView is not { } view)
        {
            return state;
        }

        var at = -1;
        for (var i = 0; i < state.Reports.Length; i++)
        {
            if (state.Reports[i].Id == view.ReportId)
            {
                at = i;
                break;
            }
        }

        if (at < 0)
        {
            return state;
        }

        var target = Math.Clamp(at + delta, 0, state.Reports.Length - 1);
        return target == at
            ? state
            : state with { ReportView = view with { ReportId = state.Reports[target].Id, Cursor = 0 } };
    }

    private static AppState ReportSelect(AppState state, int index)
    {
        if (state.ReportView is not { } view
            || state.ReportById(view.ReportId) is not { } report
            || index < 0
            || index >= report.Records.Length
            || index == view.Cursor)
        {
            return state;
        }

        return state with { ReportView = view with { Cursor = index } };
    }

    private static (AppState, IReadOnlyList<Effect>) ReportConfirm(AppState state)
    {
        if (state.ReportView is not { } view || state.ReportById(view.ReportId) is not { } report)
        {
            return (state, NoEffects);
        }

        // On the list of reports, Enter goes into the report, like → (and like Enter on a folder).
        if (view.OnReports)
        {
            return (state with { ReportView = view with { OnReports = false } }, NoEffects);
        }

        var closed = state with { ReportView = null };
        return ReportTarget(report.Kind, report.Records[view.Cursor]) is { } target
            ? (closed, [new Effect.ResolveJump(view.Pane, target, BaseDirectory: null)])
            : (closed, NoEffects);
    }

    /// <summary>
    /// Where Enter on a row goes: where the item is now when it got there; the folder it was deleted
    /// from; otherwise where it still is.
    /// </summary>
    public static string? ReportTarget(OperationKind kind, OperationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Outcome == OperationOutcome.Ok && record.Destination is { } destination)
        {
            return destination;
        }

        if (kind is OperationKind.Delete or OperationKind.Purge && record.Outcome == OperationOutcome.Ok)
        {
            return record.Source is { } gone ? Path.GetDirectoryName(gone) : null;
        }

        return record.Source ?? record.Destination;
    }
}
