using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// Keeps each pane's <see cref="ColumnBrowserLayout"/> while rows change the pane they show (a tab
/// switch, a swap, closing the split). The rows are passed in as two functions, so the bookkeeping
/// is tested without a window.
/// </summary>
internal sealed class PaneLayouts(int rowCount)
{
    /// <summary>Layouts of panes that have left a row.</summary>
    private readonly Dictionary<PaneId, ColumnBrowserLayout> saved = [];

    /// <summary>The pane each row showed at the last <see cref="Follow"/>.</summary>
    private readonly PaneId?[] shown = new PaneId?[rowCount];

    private int? seenNextTabId;

    /// <summary>
    /// Call with every state, before its columns are handed to any row. For each row that now shows
    /// another pane: <paramref name="capture"/> saves the outgoing pane's layout - all rows before any
    /// is changed - and <paramref name="show"/> gives the row the incoming pane's, or the default. The
    /// panes of a tab just opened start with the layout of the pane their row was showing: the tab
    /// is a copy, scrolled as the original.
    /// </summary>
    public void Follow(AppState state, Func<int, ColumnBrowserLayout> capture, Action<int, ColumnBrowserLayout> show)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(show);

        var tabCreated = state.NextTabId > seenNextTabId && state.ActiveTab.Value == state.NextTabId - 1;
        seenNextTabId = state.NextTabId;

        for (var row = 0; row < shown.Length; row++)
        {
            if (shown[row] is { } outgoing && outgoing != PaneInRow(state, row))
            {
                saved[outgoing] = capture(row);
            }
        }

        for (var row = 0; row < shown.Length; row++)
        {
            var incoming = PaneInRow(state, row);
            var previous = shown[row];
            shown[row] = incoming;
            if (incoming is not { } pane || previous == incoming)
            {
                continue;
            }

            var source = tabCreated && previous is { } original ? original : pane;
            show(row, saved.GetValueOrDefault(source, ColumnBrowserLayout.Default));
        }

        DropClosed(state);
    }

    private static PaneId? PaneInRow(AppState state, int row) =>
        row < state.Panes.Length ? state.Panes[row].Id : null;

    /// <summary>Forgets panes that are in neither the tab on screen nor a parked one.</summary>
    private void DropClosed(AppState state)
    {
        if (saved.Count == 0)
        {
            return;
        }

        var open = new HashSet<PaneId>();
        foreach (var pane in state.Panes)
        {
            open.Add(pane.Id);
        }

        foreach (var tab in state.OtherTabs)
        {
            foreach (var pane in tab.Panes)
            {
                open.Add(pane.Id);
            }
        }

        var gone = new List<PaneId>();
        foreach (var id in saved.Keys)
        {
            if (!open.Contains(id))
            {
                gone.Add(id);
            }
        }

        foreach (var id in gone)
        {
            saved.Remove(id);
        }
    }
}
