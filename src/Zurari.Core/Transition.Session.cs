using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>Bringing back the tabs of the last launch (7f.6).</summary>
public static partial class Transition
{
    /// <summary>
    /// Replaces the open tabs with <paramref name="session"/>'s. Every pane starts as a drive list
    /// owed a jump to its folder; only the tab that was on screen arrives now, so the others read
    /// nothing until they are first activated. Nothing usable in it: nothing happens. The input comes
    /// from a file, so anything out of range is cut or clamped rather than refused.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) RestoreSession(AppState state, SessionSnapshot? session)
    {
        if (session is not { IsUsable: true })
        {
            return (state, NoEffects);
        }

        // Tabs without panes are dropped. When the active one is among them, the nearest before it.
        var wanted = Math.Clamp(session.ActiveTabIndex, 0, session.Tabs.Length - 1);
        var usable = new List<SessionTab>(session.Tabs.Length);
        var active = 0;
        for (var i = 0; i < session.Tabs.Length; i++)
        {
            if (session.Tabs[i] is not { Panes.IsDefaultOrEmpty: false } tab)
            {
                continue;
            }

            if (i <= wanted)
            {
                active = usable.Count;
            }

            usable.Add(tab);
        }

        // Too many: keep the leftmost ones, moved right only as far as the active one needs.
        var first = Math.Max(0, active - (AppState.MaxTabs - 1));
        var count = Math.Min(usable.Count - first, AppState.MaxTabs);

        var groups = RememberedDriveGroups(state);
        var (left, effects) = Leave(state);
        var nextPaneId = left.NextPaneId;
        var nextTabId = left.NextTabId;
        var bar = ImmutableArray.CreateBuilder<Workspace>(count);
        for (var t = first; t < first + count; t++)
        {
            var saved = usable[t];
            var paneCount = Math.Min(saved.Panes.Length, 2);
            var panes = ImmutableArray.CreateBuilder<Pane>(paneCount);
            var jumps = ImmutableArray.CreateBuilder<PendingJump?>(paneCount);
            var owes = false;
            for (var p = 0; p < paneCount; p++)
            {
                var pane = saved.Panes[p];
                var jump = string.IsNullOrEmpty(pane?.Folder) ? null : new PendingJump(pane.Folder, pane.CursorName);
                owes |= jump is not null;
                jumps.Add(jump);
                panes.Add(DriveListPane(new PaneId(nextPaneId++), pane?.View ?? ViewOptions.Default, groups));
            }

            bar.Add(new Workspace(
                new TabId(nextTabId++), panes.MoveToImmutable(), Math.Clamp(saved.FocusedPane, 0, paneCount - 1))
            {
                PendingJumps = owes ? jumps.MoveToImmutable() : [],
            });
        }

        var next = Show(left, bar.MoveToImmutable(), active - first) with
        {
            NextPaneId = nextPaneId,
            NextTabId = nextTabId,
        };
        return Arrive(next, effects);
    }
}
