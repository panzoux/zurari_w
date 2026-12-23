using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>One row of a <see cref="ReversalPlan"/>.</summary>
/// <param name="Row">The row's index in the report being reversed.</param>
/// <param name="Action">What to do on disk.</param>
/// <param name="Record">
/// The new report's row if it works. Whoever runs it only fills in a different outcome and reason.
/// </param>
public sealed record ReversalItem(int Row, Reversal Action, OperationRecord Record);

/// <summary>A row the pre-flight check refused, and why.</summary>
/// <param name="Row">The row's index in the report being reversed.</param>
/// <param name="Reason">Why it cannot be put back as the disk is now.</param>
public sealed record ReversalBlock(int Row, string Reason);

/// <summary>
/// An undo or a redo (7e), decided entirely by Core: which rows of which report, what each means on
/// disk, and what the resulting report will say. Checked by the Runtime first, then run as a job.
/// </summary>
/// <param name="JobId">The job it runs as; also tells one check's answer from another's.</param>
/// <param name="ReportId">The report being reversed.</param>
/// <param name="Kind">What that report's operation was; the new report has the same kind.</param>
/// <param name="IsUndo">An undo; otherwise a redo (the reversal of an undo).</param>
/// <param name="DoneAt">When the report's operation ended: a copy changed since then is not recycled.</param>
/// <param name="Items">The rows, in the report's order.</param>
public sealed record ReversalPlan(
    int JobId, int ReportId, OperationKind Kind, bool IsUndo, DateTime DoneAt, ImmutableArray<ReversalItem> Items)
{
    /// <summary>
    /// Every row goes to the recycle bin, so Shell runs it; otherwise the job engine does. One report's
    /// rows all reverse the same way.
    /// </summary>
    public bool Recycles => !Items.IsDefaultOrEmpty && Items[0].Action is Reversal.Recycle;
}

/// <summary>A plan waiting for its check, or (with <see cref="Blocked"/>) for the user's 続行 / 中止.</summary>
/// <param name="Plan">What was asked for.</param>
/// <param name="Blocked">The rows refused; empty until the check has answered.</param>
public sealed record ReversalCheck(ReversalPlan Plan, ImmutableArray<ReversalBlock> Blocked)
{
    /// <summary>The check answered and something is blocked: the window asks.</summary>
    public bool IsAsking => !Blocked.IsDefaultOrEmpty;

    /// <summary>How many rows can still go ahead.</summary>
    public int ReadyCount => Plan.Items.Length - (Blocked.IsDefault ? 0 : Blocked.Length);
}
