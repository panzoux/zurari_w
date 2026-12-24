using System.Collections.Immutable;

namespace Zurari.Core;

public static partial class Transition
{
    private static (AppState, IReadOnlyList<Effect>) ToggleSplit(AppState state, ViewOptions? newPaneView)
    {
        if (state.Panes.Length == 2)
        {
            var kept = state.Focused;
            var dropped = state.Panes[1 - state.FocusedPane];
            var closed = state with
            {
                Panes = [kept],
                FocusedPane = 0,
                LiveJumps = state.LiveJumps.IsEmpty ? state.LiveJumps : [state.LiveJumps[state.FocusedPane]],
                Rename = null,
                InputMode = InputMode.Normal,
                RevealTarget = state.RevealTarget is { At: { } revealAt } && revealAt.Pane == dropped.Id
                    ? null
                    : state.RevealTarget,
            };

            // A preview still loading for the pane that is going would hold a worker until it times
            // out, and nothing would ever consume its result: say so.
            return dropped.Preview.Kind == PreviewKind.Loading
                ? (closed, [new Effect.CancelPreview(dropped.Id, dropped.Preview.Generation), PaneViews(closed)])
                : (closed, [PaneViews(closed)]);
        }

        var source = state.Focused.FocusedColumnOrNull;
        if (source is null)
        {
            return (state, NoEffects);
        }

        // The new pane is a copy of the focused one's whole chain - drive list, every parent, the
        // folder, the cursor in each - so ← walks up from it as from the original (zrr). Only the
        // focused column and the ones left of it: what lies right of the focus is a preview of the
        // cursor's folder, which the new pane is free to show again by moving its own cursor.
        var id = new PaneId(state.NextPaneId);
        var view = newPaneView ?? state.Focused.View;
        var shell = new Pane(id, [], 0) { View = view };
        var (columns, reads) = CopyColumns(state.Focused, state.Focused.FocusedColumn + 1, shell, view);
        var pane = shell with { Columns = columns, FocusedColumn = columns.Length - 1 };
        var next = state with
        {
            Panes = state.Panes.Add(pane),
            LiveJumps = state.LiveJumps.IsEmpty ? state.LiveJumps : state.LiveJumps.Add(null),
            NextPaneId = state.NextPaneId + 1,
        };
        reads.Add(PaneViews(next));
        return (next, reads);
    }

    /// <summary>
    /// The first <paramref name="count"/> columns of <paramref name="from"/>, for <paramref name="to"/>:
    /// without marks or a Leap filter (both belong to the pane they were made in), filtered for
    /// <paramref name="view"/>, and a read for each column still loading - the pending read answers to
    /// <paramref name="from"/>'s column, so the copy would otherwise stay Loading for ever.
    /// </summary>
    private static (ImmutableArray<Column> Columns, List<Effect> Reads) CopyColumns(
        Pane from, int count, Pane to, ViewOptions view)
    {
        var columns = ImmutableArray.CreateBuilder<Column>(count);
        var reads = new List<Effect>();
        for (var i = 0; i < count; i++)
        {
            var column = from.Columns[i];
            var copy = column.WithAllEntries(WithoutMarks(column.AllEntries), view);
            columns.Add(copy.Filter is null ? copy : copy.WithFilter(null, view, cursorToBest: false));
            if (column.Load == LoadState.Loading)
            {
                reads.Add(new Effect.ReadDirectory(to.Ref(i), column.Location));
            }
        }

        return (columns.MoveToImmutable(), reads);
    }

    private static AppState FocusPane(AppState state, PaneId id)
    {
        var index = state.IndexOfPane(id);
        if (index < 0 || index == state.FocusedPane)
        {
            return state;
        }

        return state with { FocusedPane = index, Rename = null, InputMode = InputMode.Normal };
    }

    // A rename in progress belongs to a row on screen; swapping moves panes between rows and syncing
    // replaces the columns it was typed into, so both end it (as FocusPane does).
    private static (AppState, IReadOnlyList<Effect>) SwapPanes(AppState state)
    {
        if (state.Panes.Length != 2)
        {
            return (state, NoEffects);
        }

        var swapped = state with
        {
            Panes = [state.Panes[1], state.Panes[0]],
            LiveJumps = state.LiveJumps.IsEmpty ? state.LiveJumps : [state.LiveJumps[1], state.LiveJumps[0]],
            Rename = null,
            InputMode = InputMode.Normal,
        };
        return (swapped, [PaneViews(swapped)]);
    }

    // A selection belongs to the pane where it was made, so the copy carries no marks. A column still
    // loading in the other pane is read again for this one: the pending read answers to the other
    // pane's column, so a copy of it would otherwise stay Loading for ever.
    private static (AppState, IReadOnlyList<Effect>) SyncToOtherPane(AppState state)
    {
        if (state.Panes.Length != 2)
        {
            return (state, NoEffects);
        }

        var mine = state.Focused;
        var other = state.Panes[1 - state.FocusedPane];
        var (columns, effects) = CopyColumns(other, other.Columns.Length, mine, mine.View);
        var synced = state.WithPane(mine with { Columns = columns, FocusedColumn = other.FocusedColumn });
        return (synced with { Rename = null, InputMode = InputMode.Normal }, effects);
    }

    private static (AppState, IReadOnlyList<Effect>) CopyToOtherPane(AppState state, bool isMove)
    {
        var mine = state.Focused;
        if (mine.FocusedColumnOrNull is not { } column)
        {
            return (state, NoEffects);
        }

        // The bin, the drive list: not real folders, so there is nothing here to copy from.
        if (column.Location.FilesystemPath is not { } sourceFolder)
        {
            return (state with { Notice = CannotTransferHere }, NoEffects);
        }

        var sources = column.PathsToActOn();
        if (sources.IsEmpty)
        {
            return (state, NoEffects);
        }

        // One pane: ask where to (7c) - places, then history - instead of refusing.
        if (state.Panes.Length != 2)
        {
            return OpenDestinationPicker(state, mine.FocusedRef, sourceFolder, sources, isMove);
        }

        return DestinationIn(state.Panes[1 - state.FocusedPane], sources) is { } dest
            ? TransferTo(state, mine.FocusedRef, sources, dest.Path, isMove)
            : (state with { Notice = CannotTransferHere }, NoEffects);
    }

    /// <summary>
    /// Where <c>c</c> / <c>m</c> would put things right now, or <c>null</c> when they would not start a
    /// job between the panes (one pane, nothing to act on, or a transfer that would be refused). The
    /// screen marks this row, by the very rule the keys use.
    /// </summary>
    public static TransferDestination? CurrentTransferDestination(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Panes.Length != 2 || state.Focused.FocusedColumnOrNull is not { } column)
        {
            return null;
        }

        var sources = column.PathsToActOn();
        return !sources.IsEmpty
            && DestinationIn(state.Panes[1 - state.FocusedPane], sources) is { } dest
            && TransferRefusal(sources, dest.Path, isMove: false) is null
                ? dest
                : null;
    }

    /// <summary>
    /// The folder in <paramref name="other"/> that <paramref name="sources"/> go to: the one under its
    /// focused column's cursor, else that column's own (zrr's ResolvePaneDirectory) - except when the
    /// sources are already there and the next column's cursor is on a folder that can take them.
    /// <c>null</c> when that leaves no real folder (the bin; the drive list with no drive under the cursor).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not simply the column's location: the path bar shows the folder under the cursor, and zrr
    /// shipped a bug where copying went one level above what the screen said. A drive or favorite in
    /// the drive list counts the same way. Never a row of the bin: a deleted folder looks like a
    /// directory, but is not somewhere to put things.
    /// </para>
    /// <para>
    /// The exception: after going left, the column that was left keeps its cursor on screen, and that
    /// is the folder the user sees and means.
    /// </para>
    /// </remarks>
    private static TransferDestination? DestinationIn(Pane other, ImmutableArray<string> sources)
    {
        if (other.FocusedColumnOrNull is not { } column)
        {
            return null;
        }

        if (FolderUnderCursor(other, other.FocusedColumn) is not { } first)
        {
            if (column.Location.FilesystemPath is not { } own)
            {
                return null;
            }

            first = new TransferDestination(own, null);
        }

        return FilterDropSources(first.Path, sources).IsEmpty
            && FolderUnderCursor(other, other.FocusedColumn + 1) is { } shown
            && CanReceiveAll(shown.Path, sources)
                ? shown
                : first;
    }

    /// <summary>The folder under the cursor of one column, or <c>null</c>; never one in the bin.</summary>
    private static TransferDestination? FolderUnderCursor(Pane pane, int index) =>
        index < pane.Columns.Length
            && pane.Columns[index] is { Location: not Location.RecycleBin } column
            && ChildOfCursor(column) is { FilesystemPath: { } path }
                ? new TransferDestination(path, pane.Ref(index))
                : null;

    /// <summary>Whether every one of <paramref name="sources"/> can go into <paramref name="dest"/>: none is it, holds it, or is already there.</summary>
    private static bool CanReceiveAll(string dest, ImmutableArray<string> sources) =>
        FilterDropSources(dest, sources).Length == sources.Length;

    /// <summary>
    /// Copies or moves <paramref name="sources"/> (taken from <paramref name="from"/>) into
    /// <paramref name="dest"/>, refusing with a notice what <see cref="PasteRequested"/> would drop
    /// without a word. Shared by <c>c</c>/<c>m</c> between panes and the destination picker.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) TransferTo(
        AppState state, ColumnRef from, ImmutableArray<string> sources, string dest, bool isMove)
    {
        if (TransferRefusal(sources, dest, isMove) is { } refusal)
        {
            return (state with { Notice = refusal }, NoEffects);
        }

        // `at` only checks that the source column still exists; the destination is destOverride.
        return PasteRequested(state, from, sources, isMove, destOverride: dest);
    }

    /// <summary>Why <paramref name="sources"/> cannot go into <paramref name="dest"/>, or <c>null</c> when they can.</summary>
    private static string? TransferRefusal(ImmutableArray<string> sources, string dest, bool isMove)
    {
        foreach (var source in sources)
        {
            if (IsSameOrInside(dest, source))
            {
                return "フォルダーをそれ自身の中へコピー・移動することはできません";
            }
        }

        // Everything already lives in the destination (normal right after `o`): PasteRequested would
        // drop it all without a word. Same-or-inside was refused above, so only the parent rule is left.
        return FilterDropSources(dest, sources).IsEmpty
            ? (isMove ? "移動先" : "コピー先") + "が元と同じフォルダーです"
            : null;
    }

    private const string CannotTransferHere = "ここにはコピー・移動できません";

    /// <summary>The same sources as <see cref="CopyToOtherPane"/>, handed to kbddnd instead of a job.</summary>
    private static (AppState, IReadOnlyList<Effect>) SendToWindow(AppState state)
    {
        if (state.Focused.FocusedColumnOrNull is not { } column)
        {
            return (state, NoEffects);
        }

        if (column.Location.FilesystemPath is null)
        {
            return (state with { Notice = "ここからは送れません" }, NoEffects);
        }

        var sources = column.PathsToActOn();
        return sources.IsEmpty ? (state, NoEffects) : (state, [new Effect.SendToWindow(sources)]);
    }

    private static ImmutableArray<Entry> WithoutMarks(ImmutableArray<Entry> entries)
    {
        var cleared = ImmutableArray.CreateBuilder<Entry>(entries.Length);
        foreach (var entry in entries)
        {
            cleared.Add(entry.IsMarked ? entry with { IsMarked = false } : entry);
        }

        return cleared.MoveToImmutable();
    }
}

/// <summary>Where <c>c</c> / <c>m</c> put things in the other pane.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Row">The column whose cursor row is that folder, or <c>null</c> when it is a column's own folder.</param>
public readonly record struct TransferDestination(string Path, ColumnRef? Row);
