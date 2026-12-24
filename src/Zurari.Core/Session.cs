using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>
/// The open tabs as they are kept between launches (7f.6): for each pane, the folder it was on, the
/// entry under its cursor and its view options. Closed tabs, marks, modes and history are not kept.
/// Compared by content.
/// </summary>
/// <param name="Tabs">The tabs in bar order.</param>
/// <param name="ActiveTabIndex">Which of <paramref name="Tabs"/> was on screen.</param>
public sealed record SessionSnapshot(ImmutableArray<SessionTab> Tabs, int ActiveTabIndex)
{
    /// <summary>
    /// Whether <see cref="Msg.RestoreSession"/> would bring anything back: at least one tab with at
    /// least one pane. A snapshot read from a damaged file may have none.
    /// </summary>
    public bool IsUsable
    {
        get
        {
            if (Tabs.IsDefaultOrEmpty)
            {
                return false;
            }

            foreach (var tab in Tabs)
            {
                if (tab is { Panes.IsDefaultOrEmpty: false })
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>The session <paramref name="state"/> is in.</summary>
    public static SessionSnapshot From(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var tabs = ImmutableArray.CreateBuilder<SessionTab>(state.TabCount);
        foreach (var tab in state.OtherTabs)
        {
            tabs.Add(TabOf(state, tab.Panes, tab.FocusedPane, tab.PendingJumps));
        }

        tabs.Insert(state.ActiveTabIndex, TabOf(state, state.Panes, state.FocusedPane, state.LiveJumps));
        return new SessionSnapshot(tabs.MoveToImmutable(), state.ActiveTabIndex);
    }

    /// <inheritdoc/>
    public bool Equals(SessionSnapshot? other) =>
        other is not null && ActiveTabIndex == other.ActiveTabIndex && SameItems(Tabs, other.Tabs);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(ActiveTabIndex, Tabs.IsDefault ? 0 : Tabs.Length);

    internal static bool SameItems<T>(ImmutableArray<T> left, ImmutableArray<T> right)
    {
        if (left.IsDefault || right.IsDefault)
        {
            return left.IsDefault == right.IsDefault;
        }

        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(left[i], right[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static SessionTab TabOf(
        AppState state, ImmutableArray<Pane> panes, int focusedPane, ImmutableArray<PendingJump?> jumps)
    {
        var kept = ImmutableArray.CreateBuilder<SessionPane>(panes.Length);
        for (var p = 0; p < panes.Length; p++)
        {
            var pane = panes[p];

            // A jump still owed says where the pane belongs; what it shows meanwhile does not.
            if (!jumps.IsEmpty && jumps[p] is { } jump)
            {
                kept.Add(new SessionPane(jump.Folder, jump.CursorName, pane.View));
            }
            else if (pane.FocusedColumnOrNull is { Location.FilesystemPath: { } folder } column)
            {
                // A column whose listing is still on its way has no cursor yet, only the memory of
                // where it is to go.
                var cursor = column.CursorName
                    ?? (column.Load == LoadState.Loading ? state.RecallCursor(column.Location) : null);
                kept.Add(new SessionPane(folder, cursor, pane.View));
            }
            else
            {
                kept.Add(new SessionPane(null, null, pane.View));
            }
        }

        return new SessionTab(kept.MoveToImmutable(), focusedPane);
    }
}

/// <summary>One tab of a <see cref="SessionSnapshot"/>. Compared by content.</summary>
/// <param name="Panes">One or two panes, top first.</param>
/// <param name="FocusedPane">Index into <paramref name="Panes"/> of the pane that had focus.</param>
public sealed record SessionTab(ImmutableArray<SessionPane> Panes, int FocusedPane)
{
    /// <inheritdoc/>
    public bool Equals(SessionTab? other) =>
        other is not null && FocusedPane == other.FocusedPane && SessionSnapshot.SameItems(Panes, other.Panes);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(FocusedPane, Panes.IsDefault ? 0 : Panes.Length);
}

/// <summary>One pane of a <see cref="SessionTab"/>.</summary>
/// <param name="Folder">Full path of the folder, or <c>null</c> for the drive list (and the recycle bin).</param>
/// <param name="CursorName">The <see cref="Entry.Name"/> under the cursor there, or <c>null</c>.</param>
/// <param name="View">The pane's view options.</param>
public sealed record SessionPane(string? Folder, string? CursorName, ViewOptions View);
