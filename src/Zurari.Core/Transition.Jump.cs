using System.Collections.Immutable;
using System.Globalization;

namespace Zurari.Core;

/// <summary>
/// Jump lists (7c): the history, the list picker (<c>b</c>, <c>h</c>, the destination of
/// <c>c</c>/<c>m</c> with one pane, and the tab list of 7f), the address bar (Ctrl+L), and the column chain a jump builds.
/// </summary>
public static partial class Transition
{
    /// <summary>
    /// Whether a picker or the address bar may open: not while renaming, not over a search or Leap,
    /// and not over another of themselves.
    /// </summary>
    private static bool CanOpenOverlay(AppState state) =>
        state.Rename is null && !AnyModeOpen(state) && state.Picker is null && state.Address is null
        && state.ReportView is null;

    // ---- History -------------------------------------------------------------------------------

    /// <summary>
    /// Records the focused column's folder when it is not the one focused before the message: →
    /// into a folder, ← out of one, a jump, Tab to the other pane. A cursor moving within a column
    /// records nothing - folders only peeked at would fill the history (zrr).
    /// </summary>
    private static AppState RecordFocusedVisit(AppState oldState, AppState state)
    {
        if (state.Focused.FocusedColumnOrNull is not { Location: Location.RealDirectory directory })
        {
            return state;
        }

        if (oldState.Focused.FocusedColumnOrNull is { } previous && previous.Location == directory)
        {
            return state;
        }

        return state.RecordVisit(directory.Path);
    }

    // ---- Picker --------------------------------------------------------------------------------

    private static (AppState, IReadOnlyList<Effect>) OpenPicker(AppState state, PickerKind kind)
    {
        if (kind == PickerKind.Destination || !CanOpenOverlay(state))
        {
            return (state, NoEffects);
        }

        if (kind == PickerKind.Tabs)
        {
            // Never empty: there is always the tab on screen, and it is the one highlighted.
            var tabs = PickerState.Open(state.Focused.Id, kind, TabItems(state)) with { Cursor = state.ActiveTabIndex };
            return (LeaveSortMode(state) with { Picker = tabs }, NoEffects);
        }

        var items = kind == PickerKind.Bookmarks ? Bookmarks(state) : HistoryItems(state, exclude: null);
        if (items.IsEmpty)
        {
            var notice = kind == PickerKind.Bookmarks
                ? "ピン留めした場所がありません (Ctrl+B / Ctrl+D でピン留め)"
                : "履歴がありません";
            return (state with { Notice = notice }, NoEffects);
        }

        return (LeaveSortMode(state) with { Picker = PickerState.Open(state.Focused.Id, kind, items) }, NoEffects);
    }

    /// <summary>
    /// The drive pane's places - favorites and pins, collapsed sections included - read from a drive
    /// list already on screen, the focused pane's first. A pane opened by Ctrl+W starts at a folder
    /// rather than the drive list, so any pane's will do; every drive list lists the same places.
    /// Not yet loaded is simply none.
    /// </summary>
    private static ImmutableArray<PickerItem> Bookmarks(AppState state)
    {
        var builder = ImmutableArray.CreateBuilder<PickerItem>();
        if ((DriveList(state.Focused) ?? FirstDriveList(state)) is not { } drives)
        {
            return builder.ToImmutable();
        }

        foreach (var entry in drives.AllEntries)
        {
            if (entry.Kind != EntryKind.Directory
                || entry.Group is not (EntryGroups.Favorites or EntryGroups.Pinned)
                || entry.Target?.FilesystemPath is not { } path)
            {
                continue;
            }

            builder.Add(new PickerItem(path, entry.Label));
        }

        return builder.ToImmutable();
    }

    private static Column? DriveList(Pane pane)
    {
        foreach (var column in pane.Columns)
        {
            if (column.Location is Location.Drives)
            {
                return column;
            }
        }

        return null;
    }

    private static Column? FirstDriveList(AppState state)
    {
        foreach (var pane in state.Panes)
        {
            if (DriveList(pane) is { } column)
            {
                return column;
            }
        }

        return null;
    }

    private static ImmutableArray<PickerItem> HistoryItems(AppState state, string? exclude)
    {
        var builder = ImmutableArray.CreateBuilder<PickerItem>(state.History.Length);
        foreach (var path in state.History)
        {
            if (exclude is null || !string.Equals(path, exclude, StringComparison.OrdinalIgnoreCase))
            {
                builder.Add(new PickerItem(path, path));
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// Every tab in bar order, as its row in the tab list: <c>2  docs</c> with the full path, or
    /// <c>3  down | up</c> with both, the top pane's first.
    /// </summary>
    private static ImmutableArray<PickerItem> TabItems(AppState state)
    {
        var bar = Bar(state);
        var builder = ImmutableArray.CreateBuilder<PickerItem>(bar.Length);
        for (var i = 0; i < bar.Length; i++)
        {
            var tab = bar[i];
            var (main, rest) = tab.Names;
            var split = tab.Panes.Length == 2;
            var name = split ? $"{main} | {rest}" : main;
            var path = split ? $"▲ {tab.FolderOf(0).Path}  ▼ {tab.FolderOf(1).Path}" : tab.FolderOf(0).Path;
            builder.Add(new PickerItem(path, string.Create(CultureInfo.InvariantCulture, $"{i + 1}  {name}"), tab.Id));
        }

        return builder.MoveToImmutable();
    }

    /// <summary>
    /// Delete in the tab list: closes the highlighted tab the way <see cref="CloseTab"/> does and
    /// keeps the list open, rebuilt and filtered as before, the highlight on the row that took the
    /// closed one's place. Closing the tab on screen replaces the panes, so the list is moved to the
    /// new focused one.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) PickerCloseTab(AppState state)
    {
        if (state.Picker is not { Kind: PickerKind.Tabs, Selected.Tab: { } id } picker)
        {
            return (state, NoEffects);
        }

        var (closed, effects) = CloseTab(state, id);
        var rebuilt = PickerState.Open(closed.Focused.Id, PickerKind.Tabs, TabItems(closed))
            .Filtered(picker.Query, resetCursor: true);

        // Min also gives -1 when the filter leaves no row.
        rebuilt = rebuilt with { Cursor = Math.Min(picker.Cursor, rebuilt.Visible.Length - 1) };
        return (closed with { Picker = rebuilt }, effects);
    }

    /// <summary>
    /// The folders the other tabs are on, in bar order, a split tab's focused pane first. Only real
    /// folders: a pane owed a jump counts as where that leads.
    /// </summary>
    private static void AddTabFolders(
        AppState state, HashSet<string> seen, ImmutableArray<PickerItem>.Builder items)
    {
        foreach (var tab in state.OtherTabs)
        {
            for (var n = 0; n < tab.Panes.Length; n++)
            {
                var p = n == 0 ? tab.FocusedPane : 1 - tab.FocusedPane;
                var owed = !tab.PendingJumps.IsEmpty && tab.PendingJumps[p] is not null;
                if (!owed && tab.Panes[p].FocusedColumnOrNull?.Location is not Location.RealDirectory)
                {
                    continue;
                }

                var (name, path) = tab.FolderOf(p);
                if (seen.Add(path))
                {
                    items.Add(new PickerItem(path, "タブ: " + name));
                }
            }
        }
    }

    /// <summary>
    /// <c>c</c> / <c>m</c> with one pane: where to? The other tabs' folders first, then places, then
    /// history (zrr's <c>BuildBookmarkAndHistoryList</c>), without the folder the sources are in - it would always
    /// be refused.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) OpenDestinationPicker(
        AppState state, ColumnRef from, string sourceFolder, ImmutableArray<string> sources, bool isMove)
    {
        if (!CanOpenOverlay(state))
        {
            return (state, NoEffects);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sourceFolder };
        var items = ImmutableArray.CreateBuilder<PickerItem>();
        AddTabFolders(state, seen, items);
        foreach (var item in Bookmarks(state))
        {
            if (seen.Add(item.Path))
            {
                items.Add(item);
            }
        }

        foreach (var item in HistoryItems(state, exclude: null))
        {
            if (seen.Add(item.Path))
            {
                items.Add(item);
            }
        }

        if (items.Count == 0)
        {
            return (state with { Notice = (isMove ? "移動先" : "コピー先") + "の候補がありません (ピン留めか履歴が必要です)" }, NoEffects);
        }

        var picker = PickerState.Open(from.Pane, PickerKind.Destination, items.ToImmutable()) with
        {
            Transfer = new TransferRequest(from, sources, isMove),
        };
        return (LeaveSortMode(state) with { Picker = picker }, NoEffects);
    }

    private static (AppState, IReadOnlyList<Effect>) PickerTextChanged(AppState state, string text)
    {
        if (state.Picker is not { } picker)
        {
            return (state, NoEffects);
        }

        var query = picker.Query.WithText(text);
        if (ReferenceEquals(query, picker.Query))
        {
            return (state, NoEffects);
        }

        var effects = new List<Effect>();
        query = Requesting(query, effects);
        return (state with { Picker = picker.Filtered(query, resetCursor: true) }, effects);
    }

    private static AppState PickerStep(AppState state, int delta)
    {
        if (state.Picker is not { Cursor: >= 0 } picker)
        {
            return state;
        }

        var cursor = Math.Clamp(picker.Cursor + delta, 0, picker.Visible.Length - 1);
        return cursor == picker.Cursor ? state : state with { Picker = picker with { Cursor = cursor } };
    }

    private static AppState PickerSelect(AppState state, int index)
    {
        if (state.Picker is not { } picker || index < 0 || index >= picker.Visible.Length || index == picker.Cursor)
        {
            return state;
        }

        return state with { Picker = picker with { Cursor = index } };
    }

    private static (AppState, IReadOnlyList<Effect>) PickerConfirm(AppState state)
    {
        if (state.Picker is not { Selected: { } item } picker)
        {
            return (state, NoEffects);
        }

        var closed = state with { Picker = null };
        if (picker.Kind == PickerKind.Tabs)
        {
            // A tab that has gone, or the one already on screen: ActivateTab does nothing.
            return item.Tab is { } tab ? ActivateTab(closed, tab) : (closed, NoEffects);
        }

        if (picker.Transfer is { } transfer)
        {
            return TransferTo(closed, transfer.From, transfer.Sources, item.Path, transfer.IsMove);
        }

        return (closed, [new Effect.ResolveJump(picker.Pane, item.Path, BaseDirectory: null)]);
    }

    private static AppState PickerMigemo(AppState state, string word, System.Text.RegularExpressions.Regex? pattern)
    {
        if (state.Picker is not { } picker)
        {
            return state;
        }

        var query = picker.Query.WithPattern(word, pattern);
        return ReferenceEquals(query, picker.Query) ? state : state with { Picker = picker.Filtered(query, resetCursor: false) };
    }

    // ---- Address bar ---------------------------------------------------------------------------

    private static AppState BeginAddress(AppState state)
    {
        if (!CanOpenOverlay(state))
        {
            return state;
        }

        var folder = state.Focused.FocusedColumnOrNull?.Location.FilesystemPath ?? string.Empty;
        return LeaveSortMode(state) with { Address = new AddressState(state.Focused.Id, folder) };
    }

    private static AppState BeginPathEdit(AppState state, PaneId id)
    {
        if (!CanOpenOverlay(state) || state.PaneOf(id) is not { } pane)
        {
            return state;
        }

        var column = pane.FocusedColumnOrNull;
        var path = column?.Location.FilesystemPath;
        if (column is not null
            && column.Cursor >= 0
            && column.Cursor < column.Entries.Length
            && column.Entries[column.Cursor] is { Kind: not EntryKind.Header } entry)
        {
            // A deleted file by where it came from, as the path is shown: its name in the bin means nothing.
            path = entry.OriginalPath ?? column.PathOf(entry) ?? path;
        }

        return LeaveSortMode(state) with { Address = new AddressState(id, path ?? string.Empty, Select: true) };
    }

    private static AppState AddressTextChanged(AppState state, string text)
    {
        if (state.Address is not { } address || string.Equals(address.Text, text, StringComparison.Ordinal))
        {
            return state;
        }

        return state with { Address = address with { Text = text } };
    }

    private static (AppState, IReadOnlyList<Effect>) EndAddress(AppState state, bool submit)
    {
        if (state.Address is not { } address)
        {
            return (state, NoEffects);
        }

        var closed = state with { Address = null };
        if (!submit || string.IsNullOrWhiteSpace(address.Text) || closed.PaneOf(address.Pane) is not { } pane)
        {
            return (closed, NoEffects);
        }

        var baseDirectory = pane.FocusedColumnOrNull?.Location.FilesystemPath;
        return (closed, [new Effect.ResolveJump(address.Pane, address.Text.Trim(), baseDirectory, address.Select)]);
    }

    // ---- Jumping -------------------------------------------------------------------------------

    /// <summary>
    /// Shows the full chain to <paramref name="directory"/> in <paramref name="id"/>: the drive list,
    /// the root, each folder down (zrr's <c>JumpToPathAsync</c>), so ← walks up the real ancestry.
    /// </summary>
    /// <remarks>
    /// Columns the pane already shows at the same position are kept, with their cursor moved to the
    /// next folder down when that row is there - jumping to a sibling does not reload the parents.
    /// From the first column that differs on, columns load afresh, and each ancestor's cursor arrives
    /// through <see cref="AppState.CursorMemory"/>, which <c>DirectoryLoaded</c> applies to a column
    /// that has no cursor yet.
    /// <para>
    /// With <paramref name="select"/> the focus stays on the folder's own row, one column to the left,
    /// unless that is a root the drive list has no row for (a share, a collapsed section).
    /// </para>
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) JumpResolved(
        AppState state, PaneId id, string directory, string? revealName, bool select)
    {
        if (state.PaneOf(id) is null || Chain(directory) is not { } chain)
        {
            return (state, NoEffects);
        }

        // A search or Leap on that pane would be left pointing into columns that are about to change.
        IReadOnlyList<Effect> effects = NoEffects;
        (state, effects) = EndSearch(state, id, restore: false, effects);
        (state, effects) = EndLeap(state, id, restore: false, effects);
        if (state.Rename is { } rename && rename.At.Pane == id)
        {
            state = state with { Rename = null };
        }

        var pane = state.PaneOf(id)!;
        var old = pane.Columns;
        var columns = ImmutableArray.CreateBuilder<Column>(chain.Length);
        var reads = new List<Effect>(effects);
        var keeping = true;
        for (var i = 0; i < chain.Length; i++)
        {
            var location = chain[i].Location;
            var next = i + 1 < chain.Length ? chain[i + 1].Name : revealName;
            if (keeping && i < old.Length && old[i].Location == location)
            {
                var kept = old[i];
                if (next is null)
                {
                    columns.Add(kept);
                    continue;
                }

                var index = IndexOfName(kept.Entries, next);
                if (index >= 0)
                {
                    columns.Add(index == kept.Cursor ? kept : kept with { Cursor = index });
                    continue;
                }

                // The row is not in the listing we have (a folder made outside since): read it again.
                if (i == 0)
                {
                    // The drive list stays; an unknown root (a share) just leaves its cursor alone.
                    // One not listed yet gets its cursor when the listing arrives.
                    if (kept.Entries.IsEmpty)
                    {
                        state = state.RememberCursor(location, next);
                    }

                    columns.Add(kept);
                    continue;
                }
            }

            keeping = false;
            if (next is not null)
            {
                state = state.RememberCursor(location, next);
            }

            columns.Add(new Column(location, Entries: [], Cursor: -1, Load: LoadState.Loading));
            reads.Add(new Effect.ReadDirectory(pane.Ref(i), location));
        }

        var focused = chain.Length - 1;
        if (select && revealName is null
            && (chain.Length > 2 || IndexOfName(columns[0].Entries, chain[1].Name) >= 0))
        {
            focused--;
        }

        var jumped = state.WithPane(pane with { Columns = columns.MoveToImmutable(), FocusedColumn = focused });

        // The pane has gone somewhere, so it is no longer owed a jump - this one or any other.
        jumped = ClearJump(jumped, jumped.IndexOfPane(id));
        return (jumped with { InputMode = InputMode.Normal }, reads);
    }

    /// <summary>
    /// The locations from the drive list down to <paramref name="directory"/>, each with the name its
    /// row has in the one before (the drive row's name is the root itself, <c>C:\</c>). <c>null</c>
    /// for a path with no root.
    /// </summary>
    private static (Location Location, string Name)[]? Chain(string directory)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return null;
        }

        var root = System.IO.Path.GetPathRoot(directory);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        var segments = directory[root.Length..].Split(
            ['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var chain = new (Location, string)[segments.Length + 2];
        chain[0] = (Location.Drives.Instance, string.Empty);
        Location current = new Location.RealDirectory(root);
        chain[1] = (current, root);
        for (var i = 0; i < segments.Length; i++)
        {
            current = current.Child(segments[i]);
            chain[i + 2] = (current, segments[i]);
        }

        return chain;
    }

    /// <remarks>
    /// Ignored for a pane that is not on screen: a parked one stays owed, and asks again on return.
    /// A failure for some other path (typed in the address bar) does not end an owed jump.
    /// </remarks>
    private static AppState JumpFailed(AppState state, PaneId id, string path, string error)
    {
        var index = state.IndexOfPane(id);
        if (index < 0)
        {
            return state;
        }

        var forgotten = state.ForgetVisit(path);
        var notice = ReferenceEquals(forgotten, state) ? error : error + " (履歴から削除しました)";
        if (!state.LiveJumps.IsEmpty && string.Equals(state.LiveJumps[index]?.Folder, path, StringComparison.Ordinal))
        {
            forgotten = ClearJump(forgotten, index);
        }

        return forgotten with { Notice = notice };
    }

    /// <summary>
    /// A picker or address bar whose pane has closed has nothing left to act on.
    /// </summary>
    private static AppState DropOrphanedOverlays(AppState state)
    {
        if (state.Picker is { } picker && state.IndexOfPane(picker.Pane) < 0)
        {
            state = state with { Picker = null };
        }

        if (state.Address is { } address && state.IndexOfPane(address.Pane) < 0)
        {
            state = state with { Address = null };
        }

        if (state.ReportView is { } view && state.IndexOfPane(view.Pane) < 0)
        {
            state = state with { ReportView = null };
        }

        // The 改名 box belongs to a question; once its job stops asking, it closes.
        if (state.ConflictRename is { } typing
            && (FindJobIndex(state.Jobs, typing.JobId) is var at && (at < 0 || state.Jobs[at].Status != JobStatus.WaitingConflict)))
        {
            state = state with { ConflictRename = null };
        }

        return state;
    }
}
