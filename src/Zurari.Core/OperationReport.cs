using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>What an <see cref="OperationReport"/> reports on (7d).</summary>
public enum OperationKind
{
    /// <summary>Copied by the job engine or a shell drop.</summary>
    Copy,

    /// <summary>Moved by the job engine or a shell drop.</summary>
    Move,

    /// <summary>Sent to the recycle bin.</summary>
    Delete,

    /// <summary>Deleted outright (Shift+Delete).</summary>
    Purge,

    /// <summary>Renamed in place.</summary>
    Rename,

    /// <summary>A new folder was made.</summary>
    NewFolder,
}

/// <summary>How one item of an operation ended.</summary>
public enum OperationOutcome
{
    /// <summary>Done (perhaps with some files inside skipped - see <see cref="OperationRecord.SkippedInside"/>).</summary>
    Ok,

    /// <summary>Left alone: a same-named entry was there and the user chose to skip, or the job stopped first.</summary>
    Skipped,

    /// <summary>Tried and failed; <see cref="OperationRecord.Reason"/> says why.</summary>
    Failed,
}

/// <summary>The filesystem action that would undo one row (7e runs it).</summary>
public abstract record Reversal
{
    private protected Reversal()
    {
    }

    /// <summary>Move <paramref name="From"/> back to <paramref name="To"/> - the undo of a move or a rename.</summary>
    public sealed record MoveBack(string From, string To) : Reversal;

    /// <summary>
    /// Send <paramref name="Path"/> to the recycle bin - the undo of a copy or a new folder. Recycled
    /// rather than deleted, so an undo made by mistake can still be recovered.
    /// </summary>
    public sealed record Recycle(string Path) : Reversal;

    /// <summary>Copy <paramref name="From"/> to <paramref name="To"/> again - the redo of a copy.</summary>
    public sealed record CopyAgain(string From, string To) : Reversal;

    /// <summary>Make the empty folder <paramref name="Path"/> again - the redo of a new folder.</summary>
    public sealed record MakeFolder(string Path) : Reversal;
}

/// <summary>Whether a row can be undone: ✓, × (with why), or - (never).</summary>
public abstract record UndoAvailability
{
    private protected UndoAvailability()
    {
    }

    /// <summary>✓: undoing runs <paramref name="Reversal"/>.</summary>
    public sealed record Available(Reversal Reversal) : UndoAvailability;

    /// <summary>×: the kind of operation can be undone, but this row cannot - <paramref name="Reason"/>.</summary>
    public sealed record Unavailable(string Reason) : UndoAvailability;

    /// <summary>済: already undone (or redone); the report that did it carries the way back.</summary>
    public sealed record Reversed : UndoAvailability
    {
        /// <summary>The one instance.</summary>
        public static readonly Reversed Instance = new();
    }

    /// <summary>-: nothing to undo (a failed or skipped row, a permanent delete).</summary>
    public sealed record NotApplicable : UndoAvailability
    {
        /// <summary>The one instance.</summary>
        public static readonly NotApplicable Instance = new();
    }
}

/// <summary>
/// One row of an <see cref="OperationReport"/>: what happened to one top-level item - a file, or a
/// folder with everything in it, which is what an undo would reverse.
/// </summary>
/// <param name="Source">Where it was, or <c>null</c> (a new folder has no source).</param>
/// <param name="Destination">Where it went, or <c>null</c> (a delete has no destination).</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Reason">Why it failed or was skipped; <c>null</c> when it simply worked.</param>
/// <param name="SkippedInside">Files inside a folder left alone because a same-named one was already there.</param>
/// <param name="Overwrote">
/// Something same-named was already at the destination and was replaced (or, for a shell drop,
/// perhaps kept beside it) - so moving or recycling the result would not put things back.
/// </param>
public sealed record OperationRecord(
    string? Source,
    string? Destination,
    OperationOutcome Outcome,
    string? Reason = null,
    int SkippedInside = 0,
    bool Overwrote = false)
{
    /// <summary>
    /// A folder went into a same-named one that was already there, so the result holds things this
    /// operation did not bring.
    /// </summary>
    public bool Merged { get; init; }

    /// <summary>On an undo's row: what would do the operation again. <c>null</c> everywhere else.</summary>
    public Reversal? Redo { get; init; }

    /// <summary>This row has been undone (or redone) since.</summary>
    public bool Reversed { get; init; }

    /// <summary>
    /// Why the last attempt to undo this row did not work. It may be tried again, but it no longer
    /// holds up the operations before it.
    /// </summary>
    public string? Refusal { get; init; }

    /// <summary>
    /// Whether this row of a <paramref name="kind"/> operation can be undone, and how. Pure: decided
    /// from what the producer reported, not from the disk as it is now - 7e checks that just before
    /// undoing.
    /// </summary>
    public UndoAvailability UndoFor(OperationKind kind)
    {
        if (Outcome != OperationOutcome.Ok || kind == OperationKind.Purge)
        {
            return UndoAvailability.NotApplicable.Instance;
        }

        if (Reversed)
        {
            return UndoAvailability.Reversed.Instance;
        }

        if (Redo is { } again)
        {
            return new UndoAvailability.Available(again);
        }

        if (kind == OperationKind.Delete)
        {
            return new UndoAvailability.Unavailable("ごみ箱からの復元はまだできません。ごみ箱から戻してください");
        }

        if (Overwrote)
        {
            return new UndoAvailability.Unavailable("行き先に同名の項目があった (上書き・両方残す) ため戻せません");
        }

        if (Merged)
        {
            return new UndoAvailability.Unavailable("行き先に同名のフォルダーがあり、中身が混ざったため戻せません");
        }

        if (SkippedInside > 0)
        {
            return new UndoAvailability.Unavailable(
                $"中の {SkippedInside} 件を飛ばしたため、元からあった項目と区別できません");
        }

        return kind switch
        {
            OperationKind.Copy when Destination is { } copy => new UndoAvailability.Available(new Reversal.Recycle(copy)),
            OperationKind.NewFolder when Destination is { } folder => new UndoAvailability.Available(new Reversal.Recycle(folder)),
            OperationKind.Move or OperationKind.Rename when Source is { } from && Destination is { } to =>
                new UndoAvailability.Available(new Reversal.MoveBack(to, from)),
            _ => new UndoAvailability.Unavailable("元に戻す情報がありません"),
        };
    }
}

/// <summary>
/// The result of one operation (7d, after rwf's Operation Report): one row per top-level item, with
/// its outcome and whether it can be undone. Kept in <see cref="AppState.Reports"/>.
/// </summary>
/// <param name="Id">Unique within the session, increasing - newer reports have larger ids.</param>
/// <param name="Kind">What the operation was.</param>
/// <param name="FinishedAt">When it ended (local time, stamped by whoever performed it).</param>
/// <param name="Records">One row per top-level item, in the order they were handled.</param>
public sealed record OperationReport(int Id, OperationKind Kind, DateTime FinishedAt, ImmutableArray<OperationRecord> Records)
{
    /// <summary>The report this one undid or redid (7e), or <c>null</c> for an ordinary operation.</summary>
    public int? ReversalOf { get; init; }

    /// <summary>An undo: <c>u</c> on it is a redo.</summary>
    public bool IsUndo { get; init; }

    /// <summary>Rows that can be undone and have not been refused: they come before older operations.</summary>
    public bool HasOpenRows
    {
        get
        {
            foreach (var record in Records)
            {
                if (record.Refusal is null && record.UndoFor(Kind) is UndoAvailability.Available)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Rows whose undo is ✓.</summary>
    public int UndoableCount
    {
        get
        {
            var count = 0;
            foreach (var record in Records)
            {
                if (record.UndoFor(Kind) is UndoAvailability.Available)
                {
                    count++;
                }
            }

            return count;
        }
    }
}

/// <summary>
/// The open report window (Shift+L): which report, which row, which of its two columns has the keys,
/// and the pane Enter jumps in. The columns work like the main window's: ← and → move between them,
/// ↑↓ move within the focused one.
/// </summary>
/// <param name="Pane">The pane a jump goes to.</param>
/// <param name="ReportId">The report shown - one of <see cref="AppState.Reports"/>.</param>
/// <param name="Cursor">The highlighted row of that report.</param>
public sealed record ReportViewState(PaneId Pane, int ReportId, int Cursor)
{
    /// <summary>
    /// The list of reports on the left has the keys; otherwise (the default, on opening) the shown
    /// report's rows do.
    /// </summary>
    public bool OnReports { get; init; }

    /// <summary>The ticked rows of the shown report (7e): what <c>u</c> works on. Empty: the highlighted row.</summary>
    public ImmutableSortedSet<int> Ticked { get; init; } = [];

    /// <summary>An undo waiting for its check or for the user's answer, or <c>null</c>.</summary>
    public ReversalCheck? Check { get; init; }

    /// <summary>Why <c>u</c> did nothing, shown in the detail line until the next key.</summary>
    public string? Message { get; init; }
}
