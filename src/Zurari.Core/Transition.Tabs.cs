using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>
/// Window-level tabs (7f). The tab on screen stays in <see cref="AppState.Panes"/>; the others are
/// parked as <see cref="Workspace"/> snapshots, which no message reaches. "Bar order" is the order
/// of the tabs as listed: <see cref="AppState.OtherTabs"/> with the live one put back at
/// <see cref="AppState.ActiveTabIndex"/>.
/// </summary>
public static partial class Transition
{
    private const string LastTab = "最後のタブは閉じられません";

    private static (AppState, IReadOnlyList<Effect>) NewTab(AppState state)
    {
        if (state.TabCount >= AppState.MaxTabs)
        {
            return (state with { Notice = $"タブはこれ以上開けません (最大 {AppState.MaxTabs})" }, NoEffects);
        }

        var (left, effects) = Leave(state);
        var nextPaneId = left.NextPaneId;
        var panes = ImmutableArray.CreateBuilder<Pane>(left.Panes.Length);
        for (var p = 0; p < left.Panes.Length; p++)
        {
            var source = left.Panes[p];

            // A re-read that was held back is owed to the copy too: CopyColumns reads what is Loading.
            if (state.Panes[p].NeedsRefresh)
            {
                source = source with { Columns = AllLoading(source.Columns) };
            }

            var shell = new Pane(new PaneId(nextPaneId++), [], source.FocusedColumn) { View = source.View };
            var (columns, reads) = CopyColumns(source, source.Columns.Length, shell, source.View);
            panes.Add(shell with { Columns = columns });
            effects.AddRange(reads);
        }

        var clone = new Workspace(new TabId(left.NextTabId), panes.MoveToImmutable(), left.FocusedPane)
        {
            PendingJumps = left.LiveJumps,
        };
        var index = left.ActiveTabIndex + 1;
        var next = Show(left, Bar(left).Insert(index, clone), index) with
        {
            NextPaneId = nextPaneId,
            NextTabId = left.NextTabId + 1,
        };

        // The originals' answers will name the original panes, so the copy asks for itself.
        AskOwedJumps(next, effects);
        return (next, effects);
    }

    private static (AppState, IReadOnlyList<Effect>) CloseTab(AppState state, TabId? requested)
    {
        var id = requested ?? state.ActiveTab;
        var index = BarIndexOf(state, id);
        if (index < 0)
        {
            return (state, NoEffects);
        }

        if (state.TabCount == 1)
        {
            return (state with { Notice = LastTab }, NoEffects);
        }

        var groups = RememberedDriveGroups(state);
        if (id != state.ActiveTab)
        {
            var bar = Bar(state);
            var closed = Closed(state, bar[index], groups);
            var active = index < state.ActiveTabIndex ? state.ActiveTabIndex - 1 : state.ActiveTabIndex;
            return (Show(state, bar.RemoveAt(index), active) with { ClosedTabs = closed }, NoEffects);
        }

        var (left, effects) = Leave(state);
        var tabs = Bar(left);
        var closedTabs = Closed(left, tabs[index], groups);
        tabs = tabs.RemoveAt(index);

        // The right neighbour has moved into this place; at the right end, the left one.
        return Arrive(Show(left, tabs, Math.Min(index, tabs.Length - 1)) with { ClosedTabs = closedTabs }, effects);
    }

    private static (AppState, IReadOnlyList<Effect>) ActivateTab(AppState state, TabId id) =>
        ActivateBarIndex(state, BarIndexOf(state, id));

    private static (AppState, IReadOnlyList<Effect>) CycleTab(AppState state, int delta)
    {
        var count = state.TabCount;

        // Reduced first, so no delta can overflow the sum.
        return ActivateBarIndex(state, (state.ActiveTabIndex + (delta % count) + count) % count);
    }

    private static (AppState, IReadOnlyList<Effect>) ActivateTabAt(AppState state, int index) =>
        ActivateBarIndex(state, index == -1 ? state.TabCount - 1 : index);

    /// <summary>Puts the tab at <paramref name="index"/> on screen. Out of range or already there: nothing.</summary>
    private static (AppState, IReadOnlyList<Effect>) ActivateBarIndex(AppState state, int index)
    {
        if (index < 0 || index >= state.TabCount || index == state.ActiveTabIndex)
        {
            return (state, NoEffects);
        }

        var (left, effects) = Leave(state);
        return Arrive(Show(left, Bar(left), index), effects);
    }

    /// <summary>
    /// Brings a parked tab up to date once it is on screen: every column is read again, whatever its
    /// state (answers that came while it was parked were dropped), and then each owed jump is asked.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) Arrive(AppState state, List<Effect> effects)
    {
        // Every live pane is an arriving one, and Leave left none of them in a mode.
        var (arrived, reads) = RereadWhere(state, (_, _) => true);
        effects.AddRange(reads);
        AskOwedJumps(arrived, effects);
        return (arrived, effects);
    }

    /// <summary>
    /// A <see cref="Effect.ResolveJump"/> for each live pane owed one. The jump stays owed until that
    /// pane is answered, so leaving first and coming back asks again.
    /// </summary>
    private static void AskOwedJumps(AppState state, List<Effect> effects)
    {
        for (var p = 0; p < state.LiveJumps.Length; p++)
        {
            if (state.LiveJumps[p] is { } jump)
            {
                effects.Add(new Effect.ResolveJump(
                    state.Panes[p].Id, jump.Folder, BaseDirectory: null, Reveal: jump.CursorName));
            }
        }
    }

    /// <summary>
    /// Ends what the live pane at <paramref name="index"/> is owed. With nothing owed to any pane,
    /// <see cref="AppState.LiveJumps"/> is empty again.
    /// </summary>
    private static AppState ClearJump(AppState state, int index)
    {
        if (state.LiveJumps.IsEmpty || state.LiveJumps[index] is null)
        {
            return state;
        }

        var jumps = state.LiveJumps.SetItem(index, null);
        foreach (var jump in jumps)
        {
            if (jump is not null)
            {
                return state with { LiveJumps = jumps };
            }
        }

        return state with { LiveJumps = [] };
    }

    private static AppState MoveTab(AppState state, TabId id, int toIndex)
    {
        var from = BarIndexOf(state, id);
        if (from < 0)
        {
            return state;
        }

        var to = Math.Clamp(toIndex, 0, state.TabCount - 1);
        if (to == from)
        {
            return state;
        }

        var bar = Bar(state);
        var moved = bar[from];
        bar = bar.RemoveAt(from).Insert(to, moved);
        for (var i = 0; ; i++)
        {
            if (bar[i].Id == state.ActiveTab)
            {
                return Show(state, bar, i);
            }
        }
    }

    /// <summary>
    /// Makes the live panes ready to be parked, whatever happens to them next: no search or Leap (as
    /// when a pane loses focus), no rename, and no preview - one still loading is cancelled. A read
    /// held back by an open mode is not sent: nothing would take its answer, and arriving at a tab
    /// reads everything again. The picker, the address bar and the report window name a pane
    /// that is no longer live afterwards, so <see cref="DropOrphanedOverlays"/> closes them.
    /// </summary>
    private static (AppState State, List<Effect> Effects) Leave(AppState state)
    {
        var effects = new List<Effect>();
        foreach (var id in PaneIds(state))
        {
            var pane = state.PaneOf(id)!;
            if (pane.NeedsRefresh)
            {
                state = state.WithPane(pane with { NeedsRefresh = false });
            }

            // With nothing owed, closing a mode asks for no reads.
            (state, _) = EndSearch(state, id, restore: false, NoEffects);
            (state, _) = EndLeap(state, id, restore: false, NoEffects);

            pane = state.PaneOf(id)!;
            if (pane.Preview.Kind == PreviewKind.Loading)
            {
                effects.Add(new Effect.CancelPreview(id, pane.Preview.Generation));
            }

            // A new generation, so a late answer to the old one is discarded if the tab comes back.
            state = state.WithPane(pane with
            {
                Preview = PreviewState.Initial with { Generation = pane.Preview.Generation + 1 },
            });
        }

        return (
            state with
            {
                Rename = null,
                InputMode = InputMode.Normal,
                RevealTarget = state.RevealTarget is { At: { } at } && state.IndexOfPane(at.Pane) >= 0
                    ? null
                    : state.RevealTarget,
            },
            effects);
    }

    /// <summary>Every tab in bar order, the live one as it is now.</summary>
    private static ImmutableArray<Workspace> Bar(AppState state) =>
        state.OtherTabs.Insert(
            state.ActiveTabIndex,
            new Workspace(state.ActiveTab, state.Panes, state.FocusedPane) { PendingJumps = state.LiveJumps });

    /// <summary>The state with <paramref name="bar"/> as its tabs and the one at <paramref name="index"/> live.</summary>
    private static AppState Show(AppState state, ImmutableArray<Workspace> bar, int index)
    {
        var live = bar[index];
        return state with
        {
            ActiveTab = live.Id,
            Panes = live.Panes,
            FocusedPane = live.FocusedPane,
            LiveJumps = live.PendingJumps,
            OtherTabs = bar.RemoveAt(index),
            ActiveTabIndex = index,
        };
    }

    /// <summary>Where tab <paramref name="id"/> is in bar order, or -1.</summary>
    private static int BarIndexOf(AppState state, TabId id)
    {
        if (id == state.ActiveTab)
        {
            return state.ActiveTabIndex;
        }

        for (var i = 0; i < state.OtherTabs.Length; i++)
        {
            if (state.OtherTabs[i].Id == id)
            {
                return i < state.ActiveTabIndex ? i : i + 1;
            }
        }

        return -1;
    }

    /// <summary><see cref="AppState.ClosedTabs"/> with what is kept of <paramref name="tab"/> at the front.</summary>
    private static ImmutableArray<Workspace> Closed(
        AppState state, Workspace tab, ImmutableHashSet<string> driveGroups)
    {
        var panes = ImmutableArray.CreateBuilder<Pane>(tab.Panes.Length);
        var jumps = ImmutableArray.CreateBuilder<PendingJump?>(tab.Panes.Length);
        for (var p = 0; p < tab.Panes.Length; p++)
        {
            var pane = tab.Panes[p];

            // A jump still owed says where the pane belongs; what it shows meanwhile does not.
            var jump = tab.PendingJumps.IsEmpty ? null : tab.PendingJumps[p];
            if (jump is null && pane.FocusedColumnOrNull is { Location.FilesystemPath: { } folder } column)
            {
                jump = new PendingJump(folder, column.CursorName);
            }

            jumps.Add(jump);
            panes.Add(DriveListPane(pane.Id, pane.View, driveGroups));
        }

        var closed = state.ClosedTabs.Insert(
            0, new Workspace(tab.Id, panes.MoveToImmutable(), tab.FocusedPane) { PendingJumps = jumps.MoveToImmutable() });
        return closed.Length > AppState.MaxClosedTabs ? closed.RemoveAt(closed.Length - 1) : closed;
    }

    /// <summary>A pane showing only the drive list, unread: what stands in for a folder not yet gone to.</summary>
    private static Pane DriveListPane(PaneId id, ViewOptions view, ImmutableHashSet<string> driveGroups) =>
        new(id, [new Column(Location.Drives.Instance, Entries: []) { CollapsedGroups = driveGroups }], 0) { View = view };

    /// <summary>The collapsed sections every drive list shows, or none when there is no drive list.</summary>
    private static ImmutableHashSet<string> RememberedDriveGroups(AppState state)
    {
        if (FirstDriveList(state) is { } live)
        {
            return live.CollapsedGroups;
        }

        foreach (var tabs in (ReadOnlySpan<ImmutableArray<Workspace>>)[state.OtherTabs, state.ClosedTabs])
        {
            foreach (var tab in tabs)
            {
                foreach (var pane in tab.Panes)
                {
                    if (DriveList(pane) is { } parked)
                    {
                        return parked.CollapsedGroups;
                    }
                }
            }
        }

        return ImmutableHashSet<string>.Empty;
    }

    private static ImmutableArray<Column> AllLoading(ImmutableArray<Column> columns)
    {
        var loading = ImmutableArray.CreateBuilder<Column>(columns.Length);
        foreach (var column in columns)
        {
            loading.Add(column with { Load = LoadState.Loading });
        }

        return loading.MoveToImmutable();
    }
}
