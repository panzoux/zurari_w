using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>Which window-level tab. Stable for the tab's lifetime, unlike its place in the bar.</summary>
public readonly record struct TabId(int Value);

/// <summary>A folder a pane still has to be taken to, and the entry to put its cursor on there.</summary>
/// <param name="Folder">Full path of the folder.</param>
/// <param name="CursorName">The <see cref="Entry.Name"/> for the cursor, or <c>null</c>.</param>
public sealed record PendingJump(string Folder, string? CursorName);

/// <summary>
/// A tab that is not on screen: the panes as they were when it was left, or - for a closed tab -
/// only enough to open its folders again. The tab on screen is not one of these: it lives in
/// <see cref="AppState.Panes"/> and <see cref="AppState.FocusedPane"/>.
/// </summary>
/// <param name="Id">See <see cref="TabId"/>.</param>
/// <param name="Panes">One or two panes, top first.</param>
/// <param name="FocusedPane">Index into <paramref name="Panes"/> of the pane that had focus.</param>
public sealed record Workspace(TabId Id, ImmutableArray<Pane> Panes, int FocusedPane)
{
    /// <summary>Empty, or one per pane: where that pane is owed a jump to, <c>null</c> for nowhere.</summary>
    public ImmutableArray<PendingJump?> PendingJumps { get; init; } = [];
}
