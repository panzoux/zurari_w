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

    /// <summary>What a tab showing the drive list is called.</summary>
    public const string ComputerName = "PC";

    /// <summary>What a tab showing the recycle bin is called.</summary>
    public const string RecycleBinName = "ゴミ箱";

    /// <summary>
    /// The folder pane <paramref name="index"/> stands for, by name and by full path: its focused
    /// column's - or, while it is owed a jump, where that leads, not the drive list shown meanwhile.
    /// Both empty when there is none.
    /// </summary>
    public (string Name, string Path) FolderOf(int index)
    {
        if (!PendingJumps.IsEmpty && PendingJumps[index] is { } jump)
        {
            return (LastPathSegment(jump.Folder), jump.Folder);
        }

        return Panes[index].FocusedColumnOrNull?.Location switch
        {
            null => (string.Empty, string.Empty),
            Location.Drives => (ComputerName, ComputerName),
            Location.RecycleBin => (RecycleBinName, RecycleBinName),
            var other => other.FilesystemPath is { } path
                ? (LastPathSegment(path), path)
                : (string.Empty, string.Empty),
        };
    }

    /// <summary>
    /// What the tab is called: <c>Main</c> is the focused pane's folder name, <c>Other</c> the other
    /// pane's while split and empty otherwise.
    /// </summary>
    public (string Main, string Other) Names => Panes.Length == 2
        ? (FolderOf(FocusedPane).Name, FolderOf(1 - FocusedPane).Name)
        : (FolderOf(0).Name, string.Empty);

    /// <summary>The last segment of <paramref name="path"/>; a bare drive root <c>C:\</c> gives <c>C:</c>.</summary>
    public static string LastPathSegment(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var trimmed = path.TrimEnd('\\', '/');
        var separatorIndex = trimmed.LastIndexOfAny(['\\', '/']);
        return separatorIndex < 0 ? trimmed : trimmed[(separatorIndex + 1)..];
    }
}
