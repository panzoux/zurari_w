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
        var next = state with { Panes = state.Panes.Add(pane), NextPaneId = state.NextPaneId + 1 };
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

        var swapped = state with { Panes = [state.Panes[1], state.Panes[0]], Rename = null, InputMode = InputMode.Normal };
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

        var other = state.Panes[1 - state.FocusedPane];
        if (DirectoryUnderCursor(other) is not { } dest)
        {
            return (state with { Notice = CannotTransferHere }, NoEffects);
        }

        // The sources are already there. The other pane's next column may be showing that very folder
        // with its own cursor on a subfolder - which is what the user sees and means.
        if (FilterDropSources(dest, sources).IsEmpty
            && FolderUnderNextCursor(other) is { } shown
            && CanReceiveAll(shown, sources))
        {
            dest = shown;
        }

        return TransferTo(state, mine.FocusedRef, sources, dest, isMove);
    }

    /// <summary>
    /// The folder under the cursor of the column right of <paramref name="pane"/>'s focused one, or
    /// <c>null</c>. Only a second choice, for a transfer that would otherwise be refused.
    /// </summary>
    /// <remarks>
    /// After going left, the column that was left keeps its cursor on screen, and an unfocused pane
    /// draws every column's cursor alike - so the pane looks pointed at that folder while its focused
    /// column points at the parent.
    /// </remarks>
    private static string? FolderUnderNextCursor(Pane pane)
    {
        var next = pane.FocusedColumn + 1;
        return next < pane.Columns.Length && pane.Columns[next] is { Location.FilesystemPath: not null } column
            ? ChildOfCursor(column)?.FilesystemPath
            : null;
    }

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
        foreach (var source in sources)
        {
            if (IsSameOrInside(dest, source))
            {
                return (state with { Notice = "フォルダーをそれ自身の中へコピー・移動することはできません" }, NoEffects);
            }
        }

        // Everything already lives in the destination (normal right after `o`): PasteRequested would
        // drop it all without a word. Same-or-inside was refused above, so only the parent rule is left.
        if (FilterDropSources(dest, sources).IsEmpty)
        {
            return (state with { Notice = (isMove ? "移動先" : "コピー先") + "が元と同じフォルダーです" }, NoEffects);
        }

        // `at` only checks that the source column still exists; the destination is destOverride.
        return PasteRequested(state, from, sources, isMove, destOverride: dest);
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

    /// <summary>
    /// zrr's ResolvePaneDirectory: the folder under <paramref name="pane"/>'s cursor, else its focused
    /// column's own location. <c>null</c> when that column is not itself a real directory (the drive
    /// list, the recycle bin).
    /// </summary>
    /// <remarks>
    /// Not simply the column's location: the path bar shows the folder under the cursor, and zrr
    /// shipped a bug where copying went one level above what the screen said. But never descend from
    /// a column that is not a real folder: a deleted folder in the bin looks like a directory, and a
    /// drive row would make the drive list a destination, which Ctrl+V refuses too.
    /// </remarks>
    private static string? DirectoryUnderCursor(Pane pane)
    {
        if (pane.FocusedColumnOrNull is not { Location.FilesystemPath: not null } column)
        {
            return null;
        }

        if (ChildOfCursor(column) is { FilesystemPath: { } child })
        {
            return child;
        }

        return column.Location.FilesystemPath;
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
