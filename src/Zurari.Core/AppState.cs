using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>What an <see cref="Entry"/> represents in a <see cref="Column"/>.</summary>
public enum EntryKind
{
    /// <summary>A drive root, only ever found in the virtual root column (<see cref="Location.Drives"/>).</summary>
    Drive,

    /// <summary>A directory that can be entered to extend the browser one column to the right.</summary>
    Directory,

    /// <summary>A regular file.</summary>
    File,

    /// <summary>
    /// A section label in the drive pane - お気に入り, ドライブ, and so on. Not a place: it has no
    /// target, no size and no operations.
    /// </summary>
    /// <remarks>
    /// It is nonetheless a real entry rather than something the view invents, because the cursor
    /// lands on it and <c>Space</c> collapses the section beneath it. <see cref="Column.Cursor"/>
    /// is an index into <see cref="Column.Entries"/>, so anything the cursor can reach has to live
    /// there; a header synthesized during projection would put the control's indices and Core's out
    /// of step. Search skips these - narrowing a list to "ドライブ" means nothing.
    /// </remarks>
    Header,
}

/// <summary>Load state of a <see cref="Column"/>'s <see cref="Column.Entries"/>.</summary>
public enum LoadState
{
    /// <summary>A <c>ReadDirectory</c> effect is outstanding for this column.</summary>
    Loading,

    /// <summary>Entries reflect the last successful read.</summary>
    Loaded,

    /// <summary>The last read failed; see <see cref="Column.ErrorMessage"/>.</summary>
    Error,
}

/// <summary>
/// A single item shown in a column. Contains no I/O types (BannedSymbols enforces this) —
/// everything the Runtime learns about the filesystem must be reduced to this shape first.
/// </summary>
/// <param name="Name">
/// What identifies this entry, and the path segment used to build a child column's path. In a
/// directory listing it is the file's name. In the drive pane it is the full target path, because
/// that pane is the one place two rows can share a display label - two pinned folders both called
/// <c>fol1</c>, from different roots - and the cursor follows entries by <see cref="Name"/>.
/// </param>
/// <param name="DisplayName">
/// What the user reads, when that differs from <see cref="Name"/>: <c>Windows (C:)</c> for a drive,
/// or <c>fol1 (D:\test\fol1)</c> for a favorite whose bare name would be ambiguous. <c>null</c> - the
/// normal case - means show <see cref="Name"/>.
/// </param>
/// <param name="Group">
/// Which section of the drive pane this row belongs to, or <c>null</c> outside that pane. Data
/// rather than presentation: a section-aware operation needs it, and the header rows themselves
/// carry it so a collapse knows what it is hiding.
/// </param>
/// <param name="IsHidden">
/// Whether Windows marks this hidden or system. Kept in the full listing and filtered out of the
/// visible one, so revealing them costs no read - see <see cref="ViewOptions.ShowHidden"/>.
/// </param>
/// <param name="OriginalPath">
/// Where a deleted item used to live, for rows in the recycle bin. The row is named by where the
/// item is *now* - the shell's parsing name, which is what any operation on it needs - so this is
/// the only place the thing a person recognises survives.
/// </param>
/// <param name="IsRemovable">
/// Whether the user put this row here and can take it away again. True for anything they added to
/// the drive pane, false for what is simply there - a drive, or a known folder like Downloads.
/// Independent of <see cref="Group"/>: an added folder sits in お気に入り alongside the known ones
/// and is still removable, while they are not.
/// </param>
/// <param name="Kind">What kind of item this is.</param>
/// <param name="SizeBytes">Size in bytes, or -1 when unknown/not applicable (directories, drives).</param>
/// <param name="Modified">Last-modified timestamp, or <c>default(DateTime)</c> when unknown.</param>
/// <param name="IsMarked">Whether the user has marked/selected this entry for a bulk operation.</param>
/// <param name="Target">
/// Where opening this row leads, when that is not simply "underneath the column it sits in".
/// <c>null</c> - the overwhelmingly common case - means derive it from the parent via
/// <see cref="Location.Child"/>, which costs nothing per entry. A row that points elsewhere (a
/// favorite, a pinned network share, the recycle bin) sets it explicitly.
/// </param>
public sealed record Entry(
    string Name,
    EntryKind Kind,
    long SizeBytes = -1,
    DateTime Modified = default,
    bool IsMarked = false,
    Location? Target = null,
    string? DisplayName = null,
    string? Group = null,
    bool IsRemovable = false,
    string? OriginalPath = null,
    bool IsHidden = false)
{
    /// <summary>What to render for this entry - <see cref="DisplayName"/> when it has one.</summary>
    public string Label => DisplayName ?? Name;
}

/// <summary>
/// One column of the miller-columns browser: the listing at <see cref="Location"/> plus its
/// cursor/scroll/load state.
/// </summary>
/// <param name="Location">Where this column points - see <see cref="Zurari.Core.Location"/>.</param>
/// <param name="Entries">The items currently known for this column.</param>
/// <param name="Cursor">Index of the highlighted entry in <see cref="Entries"/>, or -1 when empty.</param>
/// <param name="ScrollOffset">Index of the first visible entry, for virtualized rendering.</param>
/// <param name="Load">Whether <see cref="Entries"/> reflects a completed read, is loading, or errored.</param>
/// <param name="ErrorMessage">Set only when <see cref="Load"/> is <see cref="LoadState.Error"/>.</param>
public sealed record Column(
    Location Location,
    ImmutableArray<Entry> Entries,
    int Cursor = -1,
    int ScrollOffset = 0,
    LoadState Load = LoadState.Loading,
    string? ErrorMessage = null)
{
    private readonly ImmutableArray<Entry>? allEntries;

    /// <summary>
    /// Everything the last read returned. <see cref="Entries"/> is derived from this - the subset
    /// currently on screen, in the order it is shown.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two are the same array until something narrows or reorders the view. Keeping the full
    /// list means a view change - collapsing a section, revealing hidden files, changing the sort -
    /// is a pure transformation of data already in hand, rather than a trip back to the disk. That
    /// matters most exactly where a re-read hurts: a network share, an optical drive, a directory
    /// with a hundred thousand files in it.
    /// </para>
    /// <para>
    /// Marks live on the <see cref="Entry"/>, so they are recorded here rather than on the visible
    /// list: a mark must survive its row being hidden and come back when it is shown again, instead
    /// of being quietly dropped. Operations still act on <see cref="Entries"/> alone, so a mark you
    /// cannot see is never acted on.
    /// </para>
    /// <para>
    /// Defaults to <see cref="Entries"/> when never set, so constructing a column from a single list
    /// means "all of it is visible".
    /// </para>
    /// </remarks>
    public ImmutableArray<Entry> AllEntries
    {
        get => allEntries ?? Entries;
        init => allEntries = value;
    }

    /// <summary>
    /// Names of the sections whose rows are hidden. The header itself always stays - it is what you
    /// press to bring the section back.
    /// </summary>
    public ImmutableHashSet<string> CollapsedGroups { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>
    /// What Leap is narrowing this column to, or <c>null</c>. An input of the derived view like
    /// hidden files and collapsed sections, so <see cref="AllEntries"/> and the marks on it are
    /// untouched, and a listing that arrives while the filter is on is simply derived again.
    /// </summary>
    public NameQuery? Filter { get; init; }

    /// <summary>
    /// Narrows the visible list to <paramref name="filter"/> (or widens it again for <c>null</c>).
    /// </summary>
    /// <param name="filter">The new filter.</param>
    /// <param name="view">The pane's view options.</param>
    /// <param name="cursorToBest">
    /// Put the cursor on the best match - the first prefix match in listing order, else the first
    /// substring match, else the first migemo match - as typing does. Otherwise the cursor stays on
    /// its entry while it is still shown.
    /// </param>
    public Column WithFilter(NameQuery? filter, ViewOptions view, bool cursorToBest)
    {
        if (ReferenceEquals(filter, Filter))
        {
            return this;
        }

        var next = (this with { Filter = filter }).WithView(view);
        if (!cursorToBest || filter is null || filter.IsEmpty || next.Entries.IsEmpty)
        {
            return next;
        }

        var best = BestMatch(next.Entries, filter);
        return best == next.Cursor ? next : next with { Cursor = best };
    }

    /// <summary>Index of the best-ranked match in <paramref name="rows"/>, or 0 when none ranks.</summary>
    private static int BestMatch(ImmutableArray<Entry> rows, NameQuery filter)
    {
        int substring = -1, migemo = -1;
        for (var i = 0; i < rows.Length; i++)
        {
            switch (filter.Match(rows[i].Label))
            {
                case MatchTier.Prefix:
                    return i;
                case MatchTier.Substring when substring < 0:
                    substring = i;
                    break;
                case MatchTier.Migemo when migemo < 0:
                    migemo = i;
                    break;
            }
        }

        return substring >= 0 ? substring : Math.Max(migemo, 0);
    }

    /// <summary>
    /// Collapses or expands <paramref name="group"/>, re-deriving the visible list and keeping the
    /// cursor on the same entry - which, for the header you just pressed, means it stays put.
    /// </summary>
    public Column ToggleGroup(string group, ViewOptions view)
    {
        // Remove hands back the very same set when the group was not in it, which is precisely
        // "this section was expanded" - so one call answers the question and does the work.
        var afterRemove = CollapsedGroups.Remove(group);
        var collapsed = ReferenceEquals(afterRemove, CollapsedGroups) ? CollapsedGroups.Add(group) : afterRemove;
        return WithView(AllEntries, collapsed, view);
    }

    /// <summary>Name of the entry under the cursor, or <c>null</c> when there is none.</summary>
    public string? CursorName =>
        Cursor >= 0 && Cursor < Entries.Length ? Entries[Cursor].Name : null;

    /// <summary>
    /// Replaces what the last read returned and re-derives the visible list, keeping the cursor on
    /// the same <em>entry</em> rather than the same index.
    /// </summary>
    /// <remarks>
    /// Following the index means a file appearing or disappearing above the cursor silently moves it
    /// onto a different file - which then becomes what the next Delete or Enter acts on. Following
    /// the name is the same principle the cursor memory uses, and re-deriving will need it anyway:
    /// re-sorting moves every row.
    /// </remarks>
    public Column WithAllEntries(ImmutableArray<Entry> all, ViewOptions view) =>
        WithView(all, CollapsedGroups, view);

    /// <summary>
    /// Replaces the whole set of collapsed sections and re-derives the visible list. Used to restore
    /// what the user had collapsed when the app last ran; <see cref="ToggleGroup"/> is the
    /// one-section-at-a-time version.
    /// </summary>
    public Column WithCollapsedGroups(ImmutableHashSet<string> collapsedGroups, ViewOptions view) =>
        WithView(AllEntries, collapsedGroups, view);

    /// <summary>Re-derives the visible list under different options, keeping the cursor on its entry.</summary>
    public Column WithView(ViewOptions view) => WithView(AllEntries, CollapsedGroups, view);

    /// <summary>
    /// The full filesystem path <paramref name="entry"/> stands for, or <c>null</c> when it has none
    /// (the recycle bin, a section header's virtual target).
    /// </summary>
    /// <remarks>
    /// A row carries where it opens to (<see cref="Entry.Target"/>), which need not be under this
    /// column's own location - a favorite or a pinned share points elsewhere entirely. Only a row
    /// without one is the column's child, and even then the location decides how a child is named
    /// (<see cref="Location.ChildPath"/>): a drive row's name is already a full path. Public so the
    /// path bar and Transition answer "what is this path" the same way, rather than two copies of
    /// the rule drifting apart.
    /// </remarks>
    public string? PathOf(Entry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Target is { } target ? target.FilesystemPath : Location.ChildPath(entry.Name);
    }

    /// <summary>
    /// The paths an operation on this column acts on: the marked files and folders, or - with none
    /// marked - the one under the cursor. Empty when this column is not a real folder.
    /// </summary>
    /// <remarks>
    /// Only <see cref="Entries"/> is looked at, so a mark on a row that is hidden or in a collapsed
    /// section is never acted on (see <see cref="AllEntries"/>). Headers and drives have no
    /// operations, and a column without a filesystem path of its own (the recycle bin, the drive
    /// list) yields nothing at all: <see cref="PathOf"/> would hand back the shell's internal
    /// <c>$R…</c> names for the bin, which are not something to copy or move. The shell menu's own
    /// rule is <see cref="ShellSelection"/>.
    /// </remarks>
    public ImmutableArray<string> PathsToActOn()
    {
        if (Location.FilesystemPath is null)
        {
            return [];
        }

        var marked = ImmutableArray.CreateBuilder<string>();
        foreach (var entry in Entries)
        {
            if (entry.IsMarked && entry.Kind is EntryKind.File or EntryKind.Directory
                && PathOf(entry) is { } markedPath)
            {
                marked.Add(markedPath);
            }
        }

        if (marked.Count > 0)
        {
            return marked.ToImmutable();
        }

        return Cursor >= 0 && Cursor < Entries.Length
            && Entries[Cursor] is { Kind: EntryKind.File or EntryKind.Directory } cursorEntry
            && PathOf(cursorEntry) is { } path
                ? [path]
                : [];
    }

    /// <summary>
    /// What the shell context menu acts on: the shell's name for every marked row, wherever the
    /// column lives. Empty when nothing is marked.
    /// </summary>
    /// <remarks>
    /// Deliberately not <see cref="PathsToActOn"/>, which is for file operations by path (Ctrl+C/X,
    /// drag, <c>c</c>/<c>m</c>) and yields nothing for the bin or the drive list. The shell has its
    /// own selection, so several marked bin rows can be restored at once, and the bin row itself
    /// (named by its parsing name, which <see cref="PathOf"/> cannot give) can be marked together
    /// with drives. A section header is never a shell item.
    /// </remarks>
    public ImmutableArray<string> ShellSelection()
    {
        var result = ImmutableArray.CreateBuilder<string>();
        foreach (var entry in Entries)
        {
            if (!entry.IsMarked || entry.Kind == EntryKind.Header)
            {
                continue;
            }

            var name = entry.Target is { } target ? target.ShellParsingName : Location.ChildPath(entry.Name);
            if (name is not null)
            {
                result.Add(name);
            }
        }

        return result.ToImmutable();
    }

    /// <summary>
    /// The single place that writes <see cref="AllEntries"/>, <see cref="Entries"/> and
    /// <see cref="Cursor"/>, so they cannot drift apart.
    /// </summary>
    /// <remarks>
    /// Both must always be assigned together. <see cref="AllEntries"/> falls back to
    /// <see cref="Entries"/> when its backing field was never set - which is what lets a column be
    /// built from a single list - so a bare <c>with { Entries = … }</c> on such a column silently
    /// redefines what "everything" means, and the full list is lost. Going through here instead
    /// makes that unrepresentable.
    /// </remarks>
    private Column WithView(ImmutableArray<Entry> all, ImmutableHashSet<string> collapsedGroups, ViewOptions view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var previousName = CursorName;
        var visible = Derive(all, collapsedGroups, view, IsSortable, Filter);
        return this with
        {
            AllEntries = all,
            Entries = visible,
            CollapsedGroups = collapsedGroups,
            Cursor = ResolveCursor(visible, previousName, Cursor),
        };
    }

    /// <summary>
    /// Whether the user's sort order applies to this column at all.
    /// </summary>
    /// <remarks>
    /// The drive pane is curated: sections in a fixed order, each with fixed contents, and header
    /// rows that only mean anything where they are. Sorting it by size would scatter the headers
    /// through the drives. Hidden files will join this as a second filter, not a second exception.
    /// </remarks>
    public bool IsSortable => Location is not Location.Drives;

    /// <summary>
    /// The visible list: everything except hidden files, the rows of collapsed sections and what a
    /// Leap filter leaves out, in the order asked for.
    /// </summary>
    private static ImmutableArray<Entry> Derive(
        ImmutableArray<Entry> all,
        ImmutableHashSet<string> collapsedGroups,
        ViewOptions view,
        bool sortable,
        NameQuery? filter)
    {
        var hidesAnything = !collapsedGroups.IsEmpty || (!view.ShowHidden && HasHidden(all));
        var filters = filter is { IsEmpty: false };

        if (!hidesAnything && !sortable && !filters)
        {
            // Returning the same instance matters beyond saving a copy: the projection reuses its
            // row array when Entries is reference-equal, which is what keeps cursor movement cheap.
            return all;
        }

        if (!hidesAnything)
        {
            var shown = filters ? ApplyFilter(all, filter!) : all;
            return sortable ? Sort(shown, view.Sort) : shown;
        }

        var builder = ImmutableArray.CreateBuilder<Entry>(all.Length);
        foreach (var entry in all)
        {
            // A header survives its own section being collapsed - otherwise there would be nothing
            // left to press to bring it back. It is never hidden either: a section header is ours,
            // not the filesystem's.
            if (entry.Kind == EntryKind.Header)
            {
                builder.Add(entry);
                continue;
            }

            if (entry.IsHidden && !view.ShowHidden)
            {
                continue;
            }

            if (entry.Group is not { } group || !collapsedGroups.Contains(group))
            {
                builder.Add(entry);
            }
        }

        var visible = filters ? ApplyFilter(builder.ToImmutable(), filter!) : builder.ToImmutable();
        return sortable ? Sort(visible, view.Sort) : visible;
    }

    /// <summary>
    /// The rows <paramref name="filter"/> keeps. Migemo-only matches are kept only when nothing
    /// matched by its letters (zrr's rule: the romaji reading is a fallback, not a widening), and a
    /// section header is never kept - narrowing to "ドライブ" means nothing.
    /// </summary>
    private static ImmutableArray<Entry> ApplyFilter(ImmutableArray<Entry> rows, NameQuery filter)
    {
        var tiers = new MatchTier[rows.Length];
        var anyLiteral = false;
        for (var i = 0; i < rows.Length; i++)
        {
            tiers[i] = rows[i].Kind == EntryKind.Header ? MatchTier.None : filter.Match(rows[i].Label);
            anyLiteral |= tiers[i] is MatchTier.Prefix or MatchTier.Substring;
        }

        var kept = ImmutableArray.CreateBuilder<Entry>();
        for (var i = 0; i < rows.Length; i++)
        {
            if (tiers[i] != MatchTier.None && !(anyLiteral && tiers[i] == MatchTier.Migemo))
            {
                kept.Add(rows[i]);
            }
        }

        return kept.ToImmutable();
    }

    /// <summary>
    /// Whether anything in <paramref name="all"/> is hidden. Asked before building a new array,
    /// because the common case is a directory with nothing hidden in it, and there the derived list
    /// can stay the very same instance.
    /// </summary>
    private static bool HasHidden(ImmutableArray<Entry> all)
    {
        foreach (var entry in all)
        {
            if (entry.IsHidden)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Orders a listing. Made stable explicitly - see the comment on the index array - so two rows
    /// the mode cannot tell apart keep the order they arrived in, which for a directory listing is
    /// the Runtime's own name order.
    /// </summary>
    /// <remarks>
    /// Only <see cref="SortOrder.Mode"/> reverses. Folders stay above files, and the name that
    /// breaks a tie stays ascending: a reversed tiebreak produces an order that looks arbitrary
    /// rather than reversed, which is worse than either direction.
    /// </remarks>
    private static ImmutableArray<Entry> Sort(ImmutableArray<Entry> entries, SortOrder sort)
    {
        if (entries.Length < 2)
        {
            return entries;
        }

        var direction = sort.Descending ? -1 : 1;

        // Indices, so the original position can break the last tie. Array.Sort is an introsort and
        // is NOT stable: without this, two rows the mode and the name cannot tell apart - two files
        // called the same thing in a set of search results, say - would come out in an order that
        // varied with the size of the list.
        var order = new int[entries.Length];
        for (var i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            var a = entries[left];
            var b = entries[right];

            if (sort.DirectoriesFirst)
            {
                var byKind = IsContainer(b).CompareTo(IsContainer(a));
                if (byKind != 0)
                {
                    return byKind;
                }
            }

            var byMode = direction * CompareBy(sort.Mode, a, b);
            if (byMode != 0)
            {
                return byMode;
            }

            var byName = NaturalComparer.Instance.Compare(a.Label, b.Label);
            return byName != 0 ? byName : left.CompareTo(right);
        });

        var sorted = ImmutableArray.CreateBuilder<Entry>(entries.Length);
        foreach (var index in order)
        {
            sorted.Add(entries[index]);
        }

        return sorted.MoveToImmutable();
    }

    private static bool IsContainer(Entry entry) => entry.Kind is EntryKind.Directory or EntryKind.Drive;

    private static int CompareBy(SortMode mode, Entry a, Entry b) => mode switch
    {
        SortMode.Extension => NaturalComparer.CompareExtensions(a.Label, b.Label),
        SortMode.Size => a.SizeBytes.CompareTo(b.SizeBytes),
        SortMode.Modified => a.Modified.CompareTo(b.Modified),
        _ => NaturalComparer.Instance.Compare(a.Label, b.Label),
    };

    private static int ResolveCursor(ImmutableArray<Entry> visible, string? previousName, int previousIndex)
    {
        if (visible.IsEmpty)
        {
            return -1;
        }

        if (previousName is not null)
        {
            for (var i = 0; i < visible.Length; i++)
            {
                if (string.Equals(visible[i].Name, previousName, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        // The entry is gone (deleted, renamed, filtered away). Falling back to the index keeps the
        // cursor where it was on screen, which is what the user is looking at.
        return Math.Clamp(previousIndex, 0, visible.Length - 1);
    }
}

/// <summary>
/// What the row under the cursor is, for the purposes of previewing it - which is not the same
/// question as <see cref="EntryKind"/>.
/// </summary>
/// <remarks>
/// A drive's path is also a perfectly good directory path, so the path alone cannot say whether the
/// answer wanted is "read this file" or "how full is this volume". The row knows; the path does not.
/// </remarks>
public enum PreviewTarget
{
    /// <summary>An ordinary file: read it and show its contents.</summary>
    File,

    /// <summary>A volume - a drive or a network share - shown as how much of it is in use.</summary>
    Volume,

    /// <summary>The recycle bin: how many items it holds and what they occupy.</summary>
    RecycleBin,
}

/// <summary>What the preview pane is currently showing.</summary>
public enum PreviewKind
{
    /// <summary>No file is under the focused column's cursor - the pane is empty.</summary>
    None,

    /// <summary>An <see cref="Effect.LoadPreview"/> is outstanding for the current file.</summary>
    Loading,

    /// <summary><see cref="PreviewState.ImageBytes"/> holds the whole file, ready to decode.</summary>
    Image,

    /// <summary><see cref="PreviewState.Text"/> holds the decoded head of the file.</summary>
    Text,

    /// <summary>
    /// Not renderable (or too big, for images). <see cref="PreviewState.Text"/> holds the
    /// <see cref="FileTypeDetector"/> label instead of file content in this case - see the type's
    /// remarks.
    /// </summary>
    Binary,

    /// <summary>
    /// How full something is, rather than what is in it - see <see cref="PreviewState.Capacity"/>.
    /// A drive, a network share, or the recycle bin.
    /// </summary>
    Capacity,
}

/// <summary>
/// How much a volume holds and how much of that is in use - the preview for a drive, a network
/// share, or the recycle bin.
/// </summary>
/// <param name="Title">What the thing is called: <c>Windows (C:)</c>, <c>ゴミ箱</c>.</param>
/// <param name="TypeName">A short description of its kind: <c>NTFS · 固定ドライブ</c>, <c>光学ドライブ</c>.</param>
/// <param name="UsedBytes">
/// What is occupied, or <c>null</c> when there is nothing to measure - an empty optical drive knows
/// what it is without knowing how full it is.
/// </param>
/// <param name="TotalBytes">
/// Capacity, or <c>null</c> when the thing has none to speak of. The recycle bin has a size but no
/// size limit, so it gets a figure and no bar.
/// </param>
/// <param name="ItemCount">How many things are in it, when that is a meaningful count - the bin.</param>
/// <param name="Status">
/// Why there are no figures, when there are none: 準備できていません for a drive with no disc in it.
/// <c>null</c> when the numbers speak for themselves.
/// </param>
/// <remarks>
/// A drive that cannot answer is still worth describing. Reporting it as a failed preview said only
/// that something went wrong, when the useful thing to say is what the drive <em>is</em> - an optical
/// drive with nothing in it is not an error, it is an empty drive.
/// </remarks>
public sealed record PreviewCapacity(
    string Title,
    string TypeName,
    long? UsedBytes = null,
    long? TotalBytes = null,
    long? ItemCount = null,
    string? Status = null)
{
    /// <summary>What is left, or <c>null</c> when there is no capacity to subtract from.</summary>
    public long? FreeBytes =>
        TotalBytes is { } total && UsedBytes is { } used ? Math.Max(0, total - used) : null;

    /// <summary>How full, from 0 to 1, or <c>null</c> when there is nothing to be full of.</summary>
    public double? UsedFraction =>
        TotalBytes is { } total && total > 0 && UsedBytes is { } used
            ? Math.Clamp(used / (double)total, 0, 1)
            : null;
}

/// <summary>
/// Live state of the preview pane: a projection of whatever file sits under the focused column's
/// cursor. Reconciled after every <see cref="Msg"/> as a common post-step of
/// <see cref="Transition.Apply"/> (see <c>Transition.ReconcilePreview</c>) rather than per-branch,
/// since any cursor/focus-affecting message can change the target.
/// </summary>
/// <param name="Generation">
/// Bumped every time the target file changes. <see cref="Msg.PreviewLoaded"/>/
/// <see cref="Msg.PreviewFailed"/> carry the generation they were requested for and are ignored
/// unless it still matches - this is what makes fast cursor movement discard stale results instead
/// of flickering.
/// </param>
/// <param name="Path">Full path of the file this state describes, or <c>null</c> when <see cref="Kind"/> is <see cref="PreviewKind.None"/>.</param>
/// <param name="Kind">What is currently displayed.</param>
/// <param name="Text">
/// Decoded text content when <see cref="Kind"/> is <see cref="PreviewKind.Text"/>. Doubles as the
/// <see cref="FileTypeDetector"/> display label when <see cref="Kind"/> is
/// <see cref="PreviewKind.Binary"/> (chosen over a separate label field to keep this record small -
/// the two kinds never need both a body and a label at once). For <see cref="PreviewKind.Image"/>,
/// the type of the file the picture stands in for when it is not itself an image - "MP4 Video",
/// "PDF Document" - and <c>null</c> for an actual image. <c>null</c> otherwise.
/// </param>
/// <param name="ImageBytes">
/// The whole file's bytes when <see cref="Kind"/> is <see cref="PreviewKind.Image"/>; a capped
/// head of the file (for the hex-dump view, see <see cref="HexDump.Format"/>) when <see cref="Kind"/>
/// is <see cref="PreviewKind.Binary"/> - see <see cref="Msg.PreviewLoaded"/>'s remarks; empty
/// otherwise.
/// </param>
/// <param name="Error">Set only when a <see cref="Msg.PreviewFailed"/> was the most recent result for the current generation.</param>
/// <param name="Metadata">
/// Finder-style file metadata (size/dates, plus pixel dimensions and bit depth for images) from
/// the most recent <see cref="Msg.PreviewLoaded"/> for this generation, or <c>null</c> before any
/// result has arrived (or after a <see cref="Msg.PreviewFailed"/>, which does not carry one).
/// </param>
public sealed record PreviewState(
    int Generation,
    string? Path,
    PreviewKind Kind,
    string? Text,
    ImmutableArray<byte> ImageBytes,
    string? Error,
    PreviewMetadata? Metadata = null)
{
    /// <summary>How many attempts there are at a preview that times out: the first, then two retries.</summary>
    public const int MaxAttempts = 3;

    /// <summary>
    /// Which attempt this is at the current file, from 1. Each retry waits longer - see
    /// <c>WorkerRuntime.ThumbnailTimeoutFor</c>.
    /// </summary>
    public int Attempt { get; init; } = 1;

    /// <summary>
    /// Whether the last attempt ran out of time rather than failing. A timeout says nothing about the
    /// file - a slow disk, a busy machine - so it is the one failure worth offering to try again.
    /// </summary>
    public bool TimedOut { get; init; }

    /// <summary>Whether a retry is on offer: the last attempt timed out and attempts remain.</summary>
    public bool CanRetry => TimedOut && Attempt < MaxAttempts;

    /// <summary>
    /// How long a thumbnail is given on <paramref name="attempt"/>: 10, 20 and 30 seconds. Here
    /// rather than in the Runtime so the wait it uses and the wait the retry link promises are one
    /// number.
    /// </summary>
    public static TimeSpan WaitFor(int attempt) => TimeSpan.FromSeconds(10 * Math.Clamp(attempt, 1, MaxAttempts));

    /// <summary>
    /// Where the previewed file used to live, before it was deleted - set only for rows in the
    /// recycle bin, <c>null</c> everywhere else.
    /// </summary>
    /// <remarks>
    /// <see cref="Path"/> for such a row is the bin's own storage name
    /// (<c>C:\$Recycle.Bin\S-1-5-...\$R...</c>), which is what has to be read but says nothing about
    /// what the file is. This is the only thing that does, so the pane leads with it.
    /// </remarks>
    public string? OriginalPath { get; init; }

    /// <summary>
    /// How full the thing under the cursor is, when <see cref="Kind"/> is
    /// <see cref="PreviewKind.Capacity"/>. <c>null</c> for every other kind.
    /// </summary>
    public PreviewCapacity? Capacity { get; init; }

    /// <summary>Starting state: no file selected, generation 0.</summary>
    public static PreviewState Initial { get; } = new(
        Generation: 0, Path: null, Kind: PreviewKind.None, Text: null, ImageBytes: [], Error: null, Metadata: null);
}

/// <summary>
/// Finder-style inspector metadata for the file the preview pane currently shows - see
/// <see cref="PreviewState.Metadata"/> and <see cref="Msg.PreviewLoaded"/>. Gathered by
/// <c>Zurari.Runtime.WorkerRuntime.ExecuteLoadPreview</c> (I/O); <see cref="PixelWidth"/>,
/// <see cref="PixelHeight"/> and <see cref="BitsPerPixel"/> are only set for image kinds (parsed
/// by <see cref="ImageHeaderParser"/>) and stay <c>null</c> otherwise.
/// </summary>
/// <param name="FileName">The file's own name (no directory), e.g. <c>"photo.png"</c>.</param>
/// <param name="SizeBytes">File size in bytes.</param>
/// <param name="Created">File creation time.</param>
/// <param name="Modified">File last-write time.</param>
/// <param name="PixelWidth">Image width in pixels, when known.</param>
/// <param name="PixelHeight">Image height in pixels, when known.</param>
/// <param name="BitsPerPixel">Image bit depth (bits per pixel), when known.</param>
public sealed record PreviewMetadata(
    string FileName,
    long SizeBytes,
    DateTime Created,
    DateTime Modified,
    int? PixelWidth = null,
    int? PixelHeight = null,
    int? BitsPerPixel = null);

/// <summary>
/// A rename in progress: which row is being edited, and why the last attempt was refused.
/// </summary>
/// <param name="At">The column the row is in.</param>
/// <param name="Location">
/// The folder the row was in when the editor opened. The column at <paramref name="At"/> may since
/// have been truncated or replaced by another folder; the rename must not follow the index.
/// </param>
/// <param name="EntryName">The <see cref="Entry.Name"/> being renamed - the row's identity while editing.</param>
/// <param name="Error">
/// Why the last submission was refused, or <c>null</c>. The editor stays open showing this rather
/// than closing and reporting elsewhere: the text that needs fixing is the text still on screen.
/// </param>
/// <remarks>
/// The text being typed is deliberately <em>not</em> here. It belongs to the editor until the moment
/// it is submitted; routing every keystroke through the state machine would buy nothing and would
/// make IME composition - where a keystroke is not yet a character - something Core had to model.
/// </remarks>
public sealed record RenameState(ColumnRef At, Location Location, string EntryName, string? Error = null);

/// <summary>
/// A name to put the cursor on when a listing containing it arrives. <paramref name="At"/> names the
/// one column that may consume it (a rename or a new folder happened there, and the same directory
/// shown in the other pane must not take it); <c>null</c> lets any listing consume it (a mounted
/// image appears in every drive list).
/// </summary>
/// <param name="Name">The entry name to put the cursor on.</param>
/// <param name="At">The one column that may consume it, or <c>null</c> for any column showing <paramref name="Location"/>.</param>
/// <param name="Location">
/// The folder the listing must be of. A column index can come to show another folder before the
/// reread arrives; a reveal must not jump that folder's listing.
/// </param>
public sealed record Reveal(string Name, ColumnRef? At, Location Location);

/// <summary>Where the cursor was in one place the user has been.</summary>
/// <param name="Location">The place.</param>
/// <param name="EntryName">The <see cref="Entry.Name"/> the cursor was on.</param>
public readonly record struct RememberedCursor(Location Location, string EntryName);

/// <summary>
/// Immutable snapshot of the entire application. The UI is a projection of this
/// value; the only way it changes is <see cref="Transition.Apply"/>.
/// </summary>
public sealed record AppState
{
    /// <summary>The panes, top first. One, or two when the window is split.</summary>
    public required ImmutableArray<Pane> Panes { get; init; }

    /// <summary>Index into <see cref="Panes"/> of the pane that has keyboard focus.</summary>
    public int FocusedPane { get; init; }

    /// <summary>The <see cref="PaneId"/> the next pane created gets.</summary>
    public int NextPaneId { get; init; } = 1;

    /// <summary>The pane that has keyboard focus.</summary>
    public Pane Focused => Panes[FocusedPane];

    /// <summary>The tab on screen: the one <see cref="Panes"/> and <see cref="FocusedPane"/> belong to.</summary>
    public TabId ActiveTab { get; init; }

    /// <summary>The other tabs, in bar order with the live one left out.</summary>
    public ImmutableArray<Workspace> OtherTabs { get; init; } = [];

    /// <summary>The live tab's place in bar order.</summary>
    public int ActiveTabIndex { get; init; }

    /// <summary>The <see cref="TabId"/> the next tab created gets.</summary>
    public int NextTabId { get; init; } = 1;

    /// <summary>The live tab's <see cref="Workspace.PendingJumps"/>.</summary>
    public ImmutableArray<PendingJump?> LiveJumps { get; init; } = [];

    /// <summary>Closed tabs, newest first, at most <see cref="MaxClosedTabs"/>; folders only, no listings.</summary>
    public ImmutableArray<Workspace> ClosedTabs { get; init; } = [];

    /// <summary>The tab bar is hidden.</summary>
    public bool TabBarHidden { get; init; }

    /// <summary>How many tabs are open.</summary>
    public int TabCount => OtherTabs.Length + 1;

    /// <summary>How many tabs can be open.</summary>
    public const int MaxTabs = 20;

    /// <summary>How many closed tabs are kept.</summary>
    public const int MaxClosedTabs = 10;

    /// <summary>Index into <see cref="Panes"/> of <paramref name="id"/>, or -1 when no such pane exists.</summary>
    public int IndexOfPane(PaneId id)
    {
        for (var i = 0; i < Panes.Length; i++)
        {
            if (Panes[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The pane <paramref name="id"/>, or <c>null</c> when it no longer exists (closed).</summary>
    public Pane? PaneOf(PaneId id) => IndexOfPane(id) is var i and >= 0 ? Panes[i] : null;

    /// <summary>The column <paramref name="at"/> names, or <c>null</c> when its pane or index is gone.</summary>
    public Column? ColumnAt(ColumnRef at) =>
        PaneOf(at.Pane) is { } pane && at.Index >= 0 && at.Index < pane.Columns.Length
            ? pane.Columns[at.Index]
            : null;

    /// <summary>
    /// The view options of the pane <paramref name="at"/> names. <c>at.Pane</c> must exist; callers
    /// resolve <c>ColumnAt(at)</c> first. Throws otherwise.
    /// </summary>
    public ViewOptions ViewAt(ColumnRef at) => PaneOf(at.Pane)!.View;

    /// <summary>
    /// Replaces the pane with <paramref name="pane"/>'s id. Unknown id: returns this state unchanged.
    /// Also returns this state unchanged (rather than an equal copy) when <paramref name="pane"/> is
    /// the very instance already in that slot, so a no-op write keeps state identity.
    /// </summary>
    public AppState WithPane(Pane pane)
    {
        ArgumentNullException.ThrowIfNull(pane);
        var index = IndexOfPane(pane.Id);
        return index < 0 || ReferenceEquals(Panes[index], pane) ? this : this with { Panes = Panes.SetItem(index, pane) };
    }

    /// <summary>Replaces the column <paramref name="at"/> names. Unknown pane or index: returns this state unchanged.</summary>
    public AppState WithColumn(ColumnRef at, Column column)
    {
        ArgumentNullException.ThrowIfNull(column);
        var index = IndexOfPane(at.Pane);
        if (index < 0)
        {
            return this;
        }

        var pane = Panes[index];
        return at.Index < 0 || at.Index >= pane.Columns.Length
            ? this
            : WithPane(pane with { Columns = pane.Columns.SetItem(at.Index, column) });
    }

    /// <summary>Background copy/move jobs, in submission order.</summary>
    public ImmutableArray<Job> Jobs { get; init; } = [];

    /// <summary>The <see cref="Job.JobId"/> to assign to the next job created by <c>PasteRequested</c>.</summary>
    public int NextJobId { get; init; } = 1;

    /// <summary>
    /// A short message for the status bar - the result of something the user asked for that has no
    /// other visible outcome. <c>null</c> when there is nothing to say.
    /// </summary>
    /// <remarks>
    /// Cleared as soon as the user moves on - the cursor moves (see <c>Transition.ReconcilePreview</c>)
    /// or any key is pressed (<see cref="Msg.DismissNotice"/>) - so it reads as a reply to what was
    /// just done rather than a message that lingers. Eject is what this is for:
    /// a drive that will not eject otherwise does nothing at all, which is indistinguishable from a
    /// key that is not wired up.
    /// </remarks>
    public string? Notice { get; init; }

    /// <summary>
    /// Where the cursor was, per place the user has been. Most recent first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// By entry <em>name</em>, never index: an index means something different after a sort, a
    /// delete, or anything appearing above it - and the whole point is to come back to the file you
    /// were looking at, not to the fourth row.
    /// </para>
    /// <para>
    /// Capped at <see cref="MaxRememberedCursors"/> and dropped oldest-first, which is what makes
    /// the cap an invariant rather than a hope: without one this grows for as long as the app runs,
    /// and the property tests would grow it without bound in a few thousand generated messages.
    /// Session-only, deliberately - where you were an hour ago is a memory, not a preference.
    /// </para>
    /// </remarks>
    public ImmutableArray<RememberedCursor> CursorMemory { get; init; } = [];

    /// <summary>The rename being typed, or <c>null</c> when nothing is being renamed.</summary>
    public RenameState? Rename { get; init; }

    /// <summary>What the next input means - see <see cref="Core.InputMode"/>.</summary>
    public InputMode InputMode { get; init; } = InputMode.Normal;

    /// <summary>
    /// An entry name to put the cursor on as soon as a listing containing it arrives, or
    /// <c>null</c>. Consumed and cleared by the first <see cref="Msg.DirectoryLoaded"/> that may take
    /// it (see <see cref="Reveal"/>). Dropped when the pane it names is
    /// closed, and when the read it waits for fails.
    /// </summary>
    /// <remarks>
    /// Mounting an image is the first use: the new drive does not exist until the listing is re-read,
    /// so "put the cursor on it" cannot be done at the moment the request is made. The same shape is
    /// what "the cursor lands on the folder you just created" will need.
    /// </remarks>
    public Reveal? RevealTarget { get; init; }

    /// <summary>
    /// Full paths of entries the user has cut (Ctrl+X) but not yet pasted - Explorer-style "dim the
    /// cut rows" feedback. Set wholesale by <see cref="Msg.SetCutPending"/> (replacing whatever was
    /// there); cleared automatically by <see cref="Msg.PasteRequested"/>, since any paste consumes
    /// the pending-cut look regardless of what was pasted. Empty by default.
    /// </summary>
    public ImmutableArray<string> CutPending { get; init; } = [];

    /// <summary>
    /// Folders the focused column has shown this session, newest first (7c, <c>h</c>). Case-insensitive
    /// without duplicates - a revisit moves the folder to the front - and capped at
    /// <see cref="MaxHistory"/>. Session only, like <see cref="CursorMemory"/>.
    /// </summary>
    public ImmutableArray<string> History { get; init; } = [];

    /// <summary>How many folders <see cref="History"/> keeps (zrr's limit).</summary>
    public const int MaxHistory = 100;

    /// <summary>The open list picker (<c>b</c>, <c>h</c>, the destination of <c>c</c>/<c>m</c>), or <c>null</c>.</summary>
    public PickerState? Picker { get; init; }

    /// <summary>The address bar being typed (Ctrl+L), or <c>null</c>.</summary>
    public AddressState? Address { get; init; }

    /// <summary>
    /// The latest operations' reports (7d), newest first, at most <see cref="MaxReports"/>. Session
    /// only; the lasting record is the operation log file the Runtime appends to.
    /// </summary>
    public ImmutableArray<OperationReport> Reports { get; init; } = [];

    /// <summary>
    /// How many operations <see cref="Reports"/> keeps (rwf's default undo history). Undos and redos
    /// do not count, or undoing would push out what is left to undo.
    /// </summary>
    public const int MaxOperations = 10;

    /// <summary>How many reports <see cref="Reports"/> keeps in all, undos and redos included.</summary>
    public const int MaxReports = 40;

    /// <summary>The <see cref="OperationReport.Id"/> the next report gets.</summary>
    public int NextReportId { get; init; } = 1;

    /// <summary>The open report window (Shift+L), or <c>null</c>.</summary>
    public ReportViewState? ReportView { get; init; }

    /// <summary>
    /// The same-name dialog's 改名 box, or <c>null</c> while it shows its buttons (or is not open).
    /// The dialog itself is open whenever a job is <see cref="JobStatus.WaitingConflict"/>.
    /// </summary>
    public ConflictRenameState? ConflictRename { get; init; }

    /// <summary>The task panel at the bottom is hidden (Alt+T).</summary>
    public bool TaskPanelHidden { get; init; }

    /// <summary>The preview is hidden in every pane (Ctrl+Shift+V). Nothing is loaded for it meanwhile.</summary>
    public bool PreviewHidden { get; init; }

    /// <summary>The job the same-name dialog is asking for - the first one waiting - or <c>null</c>.</summary>
    public Job? AskingJob
    {
        get
        {
            foreach (var job in Jobs)
            {
                if (job.Status == JobStatus.WaitingConflict)
                {
                    return job;
                }
            }

            return null;
        }
    }

    /// <summary>The report with <paramref name="id"/>, or <c>null</c> when it has been dropped.</summary>
    public OperationReport? ReportById(int id)
    {
        foreach (var report in Reports)
        {
            if (report.Id == id)
            {
                return report;
            }
        }

        return null;
    }

    /// <summary>Puts <paramref name="path"/> at the front of <see cref="History"/>.</summary>
    public AppState RecordVisit(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!History.IsDefaultOrEmpty && string.Equals(History[0], path, StringComparison.OrdinalIgnoreCase))
        {
            return this;
        }

        var kept = ImmutableArray.CreateBuilder<string>(Math.Min(History.Length + 1, MaxHistory));
        kept.Add(path);
        foreach (var visited in History)
        {
            if (kept.Count == MaxHistory)
            {
                break;
            }

            if (!string.Equals(visited, path, StringComparison.OrdinalIgnoreCase))
            {
                kept.Add(visited);
            }
        }

        return this with { History = kept.ToImmutable() };
    }

    /// <summary>
    /// <see cref="History"/> without <paramref name="path"/>, or this same state when it is not there.
    /// </summary>
    public AppState ForgetVisit(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        for (var i = 0; i < History.Length; i++)
        {
            if (string.Equals(History[i], path, StringComparison.OrdinalIgnoreCase))
            {
                return this with { History = History.RemoveAt(i) };
            }
        }

        return this;
    }

    /// <summary>Starting state: one pane with a single, still-loading virtual root column (the drive list).</summary>
    public static AppState Initial { get; } = SinglePane([new Column(Location.Drives.Instance, Entries: [])]);

    /// <summary>A state with one pane showing <paramref name="columns"/>. For startup and tests.</summary>
    public static AppState SinglePane(ImmutableArray<Column> columns, int focusedColumn = 0) =>
        new() { Panes = [new Pane(new PaneId(0), columns, focusedColumn)], FocusedPane = 0, NextPaneId = 1 };

    /// <summary>
    /// How many places <see cref="CursorMemory"/> keeps. Deep enough to cover a session's worth of
    /// moving around, small enough that a linear scan of it is not worth thinking about.
    /// </summary>
    public const int MaxRememberedCursors = 64;

    /// <summary>
    /// Records where the cursor is in <paramref name="location"/>, moving it to the front and
    /// dropping the oldest once the cap is reached.
    /// </summary>
    public AppState RememberCursor(Location location, string entryName)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(entryName);

        var kept = ImmutableArray.CreateBuilder<RememberedCursor>(Math.Min(CursorMemory.Length + 1, MaxRememberedCursors));
        kept.Add(new RememberedCursor(location, entryName));
        foreach (var remembered in CursorMemory)
        {
            if (kept.Count == MaxRememberedCursors)
            {
                break;
            }

            if (remembered.Location != location)
            {
                kept.Add(remembered);
            }
        }

        return this with { CursorMemory = kept.ToImmutable() };
    }

    /// <summary>The entry the cursor was last on in <paramref name="location"/>, or <c>null</c>.</summary>
    public string? RecallCursor(Location location)
    {
        foreach (var remembered in CursorMemory)
        {
            if (remembered.Location == location)
            {
                return remembered.EntryName;
            }
        }

        return null;
    }

    /// <summary>
    /// Checks the invariants that every reachable <see cref="AppState"/> must satisfy. Returns an
    /// empty list when the state is valid; otherwise one human-readable description per violation.
    /// Intended for tests (property-based tests call this after every transition), not production
    /// hot paths.
    /// </summary>
    public IReadOnlyList<string> CheckInvariants()
    {
        var violations = new List<string>();

        if (Panes.IsDefaultOrEmpty || Panes.Length > 2)
        {
            violations.Add($"Panes holds {(Panes.IsDefault ? 0 : Panes.Length)} panes; expected 1 or 2 panes.");
            return violations;
        }

        if (FocusedPane < 0 || FocusedPane >= Panes.Length)
        {
            violations.Add($"FocusedPane {FocusedPane} is out of range [0, {Panes.Length}).");
        }

        var seenPanes = new HashSet<PaneId>();
        for (var p = 0; p < Panes.Length; p++)
        {
            var pane = Panes[p];
            if (!seenPanes.Add(pane.Id))
            {
                violations.Add($"Panes holds {pane.Id} more than once.");
            }

            if (pane.Id.Value < 0 || pane.Id.Value >= NextPaneId)
            {
                violations.Add($"Panes[{p}].Id {pane.Id.Value} is not in [0, NextPaneId {NextPaneId}).");
            }

            if (pane.Preview.Attempt < 1 || pane.Preview.Attempt > PreviewState.MaxAttempts)
            {
                violations.Add($"Panes[{p}].Preview.Attempt is outside 1.." + PreviewState.MaxAttempts);
            }

            // A search or Leap closes when its pane loses focus.
            if (pane.HasMode && p != FocusedPane)
            {
                violations.Add($"Panes[{p}] has a search or Leap open but is not the focused pane.");
            }

            CheckColumns(pane, $"Panes[{p}].", violations);
        }

        CheckTabs(seenPanes, violations);

        if (Rename is not null && IndexOfPane(Rename.At.Pane) < 0)
        {
            violations.Add($"Rename names {Rename.At.Pane}, which is not a live pane.");
        }

        if (RevealTarget is { At: { } revealAt } && IndexOfPane(revealAt.Pane) < 0)
        {
            violations.Add($"RevealTarget names {revealAt.Pane}, which is not a live pane.");
        }

        CheckJumpLists(violations);

        CheckDriveLists(violations);

        if (CursorMemory.Length > MaxRememberedCursors)
        {
            violations.Add(
                $"CursorMemory holds {CursorMemory.Length} entries, over the cap of {MaxRememberedCursors}.");
        }

        if (!CursorMemory.IsDefaultOrEmpty)
        {
            var seenLocations = new HashSet<Location>();
            foreach (var remembered in CursorMemory)
            {
                if (!seenLocations.Add(remembered.Location))
                {
                    violations.Add($"CursorMemory holds {remembered.Location} more than once.");
                }
            }
        }

        if (!Jobs.IsDefaultOrEmpty)
        {
            var seenJobIds = new HashSet<int>();
            foreach (var job in Jobs)
            {
                if (!seenJobIds.Add(job.JobId))
                {
                    violations.Add($"Jobs contains duplicate JobId {job.JobId}.");
                }
            }
        }

        return violations;
    }

    /// <summary>Window-level tabs (7f). <paramref name="seenPanes"/> holds the live panes' ids.</summary>
    private void CheckTabs(HashSet<PaneId> seenPanes, List<string> violations)
    {
        if (ActiveTabIndex < 0 || ActiveTabIndex > OtherTabs.Length)
        {
            violations.Add($"ActiveTabIndex {ActiveTabIndex} is out of range [0, {OtherTabs.Length}].");
        }

        if (TabCount > MaxTabs)
        {
            violations.Add($"There are {TabCount} tabs, over the cap of {MaxTabs}.");
        }

        if (ClosedTabs.Length > MaxClosedTabs)
        {
            violations.Add($"ClosedTabs holds {ClosedTabs.Length} tabs, over the cap of {MaxClosedTabs}.");
        }

        if (!LiveJumps.IsEmpty && LiveJumps.Length != Panes.Length)
        {
            violations.Add($"LiveJumps holds {LiveJumps.Length} jumps for {Panes.Length} panes.");
        }

        var seenTabs = new HashSet<TabId>();
        CheckTabId(ActiveTab, "ActiveTab", seenTabs, violations);
        CheckWorkspaces(OtherTabs, "OtherTabs", seenTabs, seenPanes, violations);
        CheckWorkspaces(ClosedTabs, "ClosedTabs", seenTabs, seenPanes, violations);
    }

    private void CheckTabId(TabId id, string where, HashSet<TabId> seenTabs, List<string> violations)
    {
        if (!seenTabs.Add(id))
        {
            violations.Add($"{where} repeats {id}.");
        }

        if (id.Value < 0 || id.Value >= NextTabId)
        {
            violations.Add($"{where} id {id.Value} is not in [0, NextTabId {NextTabId}).");
        }
    }

    private void CheckWorkspaces(
        ImmutableArray<Workspace> tabs,
        string name,
        HashSet<TabId> seenTabs,
        HashSet<PaneId> seenPanes,
        List<string> violations)
    {
        for (var t = 0; t < tabs.Length; t++)
        {
            var tab = tabs[t];
            var where = $"{name}[{t}]";
            CheckTabId(tab.Id, where, seenTabs, violations);

            if (tab.Panes.IsDefaultOrEmpty || tab.Panes.Length > 2)
            {
                violations.Add($"{where} holds {(tab.Panes.IsDefault ? 0 : tab.Panes.Length)} panes; expected 1 or 2 panes.");
                continue;
            }

            if (tab.FocusedPane < 0 || tab.FocusedPane >= tab.Panes.Length)
            {
                violations.Add($"{where}.FocusedPane {tab.FocusedPane} is out of range [0, {tab.Panes.Length}).");
            }

            if (!tab.PendingJumps.IsEmpty && tab.PendingJumps.Length != tab.Panes.Length)
            {
                violations.Add($"{where} holds {tab.PendingJumps.Length} jumps for {tab.Panes.Length} panes.");
            }

            for (var p = 0; p < tab.Panes.Length; p++)
            {
                var pane = tab.Panes[p];
                var prefix = $"{where}.Panes[{p}].";
                if (!seenPanes.Add(pane.Id))
                {
                    violations.Add($"{prefix}Id repeats {pane.Id}.");
                }

                if (pane.Id.Value < 0 || pane.Id.Value >= NextPaneId)
                {
                    violations.Add($"{prefix}Id {pane.Id.Value} is not in [0, NextPaneId {NextPaneId}).");
                }

                if (pane.HasMode || pane.NeedsRefresh)
                {
                    violations.Add(prefix + "has a search, Leap or owed refresh while not on screen.");
                }

                if (pane.Preview.Kind != PreviewKind.None || !pane.Preview.ImageBytes.IsEmpty)
                {
                    violations.Add(prefix + "holds a preview while not on screen.");
                }

                CheckColumns(pane, prefix, violations);
            }
        }
    }

    /// <summary>One remembered set of collapsed sections, shown by every drive list (see Transition.Collapse).</summary>
    private void CheckDriveLists(List<string> violations)
    {
        ImmutableHashSet<string>? driveGroups = null;
        CheckDriveLists(Panes, "Panes", ref driveGroups, violations);
        for (var t = 0; t < OtherTabs.Length; t++)
        {
            CheckDriveLists(OtherTabs[t].Panes, $"OtherTabs[{t}].Panes", ref driveGroups, violations);
        }

        for (var t = 0; t < ClosedTabs.Length; t++)
        {
            CheckDriveLists(ClosedTabs[t].Panes, $"ClosedTabs[{t}].Panes", ref driveGroups, violations);
        }
    }

    private static void CheckDriveLists(
        ImmutableArray<Pane> panes, string name, ref ImmutableHashSet<string>? driveGroups, List<string> violations)
    {
        for (var p = 0; p < panes.Length; p++)
        {
            foreach (var column in panes[p].Columns)
            {
                if (column.Location is not Location.Drives)
                {
                    continue;
                }

                if (driveGroups is null)
                {
                    driveGroups = column.CollapsedGroups;
                }
                else if (!driveGroups.SetEquals(column.CollapsedGroups))
                {
                    violations.Add($"{name}[{p}] holds a drive list whose CollapsedGroups differs from another drive list's.");
                }
            }
        }
    }

    /// <summary>History, the picker and the address bar (7c).</summary>
    private void CheckJumpLists(List<string> violations)
    {
        if (History.Length > MaxHistory)
        {
            violations.Add($"History holds {History.Length} folders, over the cap of {MaxHistory}.");
        }

        if (!History.IsDefaultOrEmpty)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in History)
            {
                if (!seen.Add(path))
                {
                    violations.Add($"History holds {path} more than once.");
                }
            }
        }

        if (Picker is { } picker)
        {
            if (IndexOfPane(picker.Pane) < 0)
            {
                violations.Add($"Picker names {picker.Pane}, which is not a live pane.");
            }

            if (picker.Visible.IsEmpty ? picker.Cursor != -1 : picker.Cursor < 0 || picker.Cursor >= picker.Visible.Length)
            {
                violations.Add($"Picker.Cursor {picker.Cursor} does not fit {picker.Visible.Length} visible rows.");
            }

            foreach (var index in picker.Visible)
            {
                if (index < 0 || index >= picker.Items.Length)
                {
                    violations.Add($"Picker.Visible holds {index}, outside its {picker.Items.Length} items.");
                }
            }

            if ((picker.Kind == PickerKind.Destination) != (picker.Transfer is not null))
            {
                violations.Add("Picker.Transfer is set exactly when the picker chooses a destination.");
            }
        }

        if (Address is { } address && IndexOfPane(address.Pane) < 0)
        {
            violations.Add($"Address names {address.Pane}, which is not a live pane.");
        }

        if (Picker is not null && Address is not null)
        {
            violations.Add("A picker and the address bar are open at once.");
        }

        CheckReports(violations);

        // The 改名 box answers a question that is still being asked.
        if (ConflictRename is { } typing)
        {
            var asking = false;
            foreach (var job in Jobs)
            {
                asking |= job.JobId == typing.JobId && job.Status == JobStatus.WaitingConflict;
            }

            if (!asking)
            {
                violations.Add($"ConflictRename names job {typing.JobId}, which is not asking.");
            }
        }

        foreach (var job in Jobs)
        {
            if ((job.Status == JobStatus.WaitingConflict) != (job.Conflict is not null))
            {
                violations.Add($"Job {job.JobId} is {job.Status} with Conflict {(job.Conflict is null ? "unset" : "set")}.");
            }
        }
    }

    /// <summary>Operation reports and the report window (7d).</summary>
    private void CheckReports(List<string> violations)
    {
        if (Reports.Length > MaxReports)
        {
            violations.Add($"Reports holds {Reports.Length}, over the cap of {MaxReports}.");
        }

        for (var i = 0; i < Reports.Length; i++)
        {
            if (Reports[i].Records.IsDefaultOrEmpty)
            {
                violations.Add($"Report {Reports[i].Id} has no rows.");
            }

            if (Reports[i].Id >= NextReportId)
            {
                violations.Add($"Report {Reports[i].Id} is not below NextReportId {NextReportId}.");
            }

            if (i > 0 && Reports[i].Id >= Reports[i - 1].Id)
            {
                violations.Add("Reports are not newest first with unique ids.");
            }
        }

        if (ReportView is not { } view)
        {
            return;
        }

        if (IndexOfPane(view.Pane) < 0)
        {
            violations.Add($"ReportView names {view.Pane}, which is not a live pane.");
        }

        if (ReportById(view.ReportId) is not { } shown)
        {
            violations.Add($"ReportView shows report {view.ReportId}, which is not kept.");
        }
        else if (view.Cursor < 0 || view.Cursor >= shown.Records.Length)
        {
            violations.Add($"ReportView.Cursor {view.Cursor} does not fit {shown.Records.Length} rows.");
        }
        else
        {
            foreach (var row in view.Ticked)
            {
                if (row < 0 || row >= shown.Records.Length)
                {
                    violations.Add($"ReportView ticks row {row} of {shown.Records.Length}.");
                }
                else if (shown.Records[row].UndoFor(shown.Kind) is not UndoAvailability.Available)
                {
                    violations.Add($"ReportView ticks row {row}, which cannot be undone.");
                }
            }
        }

        if (Picker is not null || Address is not null)
        {
            violations.Add("The report window is open with a picker or the address bar.");
        }
    }

    /// <summary>Checks the per-column invariants of one pane, prefixing each violation with <paramref name="prefix"/>.</summary>
    private static void CheckColumns(Pane pane, string prefix, List<string> violations)
    {
        if (pane.Columns.IsDefaultOrEmpty)
        {
            violations.Add(prefix + "Columns must be non-empty.");
            return;
        }

        if (pane.FocusedColumn < 0 || pane.FocusedColumn >= pane.Columns.Length)
        {
            violations.Add($"{prefix}FocusedColumn {pane.FocusedColumn} is out of range [0, {pane.Columns.Length}).");
        }

        for (var i = 0; i < pane.Columns.Length; i++)
        {
            var column = pane.Columns[i];

            if (column.Entries.IsEmpty)
            {
                if (column.Cursor != -1)
                {
                    violations.Add($"{prefix}Columns[{i}].Cursor is {column.Cursor} but Entries is empty (expected -1).");
                }
            }
            else if (column.Cursor < 0 || column.Cursor >= column.Entries.Length)
            {
                violations.Add($"{prefix}Columns[{i}].Cursor {column.Cursor} is out of range [0, {column.Entries.Length}).");
            }

            if (column.Load == LoadState.Error && column.ErrorMessage is null)
            {
                violations.Add($"{prefix}Columns[{i}].Load is Error but ErrorMessage is null.");
            }

            // Entries is a view onto AllEntries: the same objects, none invented, none shown twice.
            //
            // This used to say "subsequence", which additionally required the visible rows to keep
            // the order the read produced. Sorting is precisely the act of not doing that, so the
            // property could not survive 6e.1. What it was actually guarding - a visible row that no
            // read ever produced, or one row appearing twice - is guarded by the subset check, and
            // that part still holds.
            if (!IsSubsetOfAll(column))
            {
                violations.Add($"{prefix}Columns[{i}].Entries contains rows that are not in AllEntries.");
            }

            // There is deliberately no parent/child relationship checked between adjacent columns.
            // The old invariant required Columns[i].Path to start with Columns[i-1].Path, which was
            // only ever true because child locations were built by concatenating onto the parent.
            // Now a row carries its own Entry.Target, so a column can legitimately point somewhere
            // unrelated to the one on its left - that is exactly what a favorite, a pinned network
            // share, or the recycle bin does. String containment would reject all of them.

            // A filter is Leap's, on the column it is narrowing - the focused one - and nowhere else.
            if (column.Filter is not null && (pane.Leap is null || i != pane.FocusedColumn))
            {
                violations.Add($"{prefix}Columns[{i}] has a filter outside the focused column of an open Leap.");
            }
        }

        CheckModeInvariants(pane, prefix, violations);
    }

    private static void CheckModeInvariants(Pane pane, string prefix, List<string> violations)
    {
        if (pane.Search is not null && pane.Leap is not null)
        {
            violations.Add(prefix + "has both a search and a Leap open.");
        }

        if (pane.NeedsRefresh && !pane.HasMode)
        {
            violations.Add(prefix + "NeedsRefresh is set with no mode open to hold it back.");
        }

        if (pane.Search is { } search)
        {
            if (search.ColumnIndex != pane.FocusedColumn || search.ColumnIndex >= pane.Columns.Length)
            {
                violations.Add($"{prefix}Search.ColumnIndex {search.ColumnIndex} is not the focused column.");
            }
            else
            {
                var entries = pane.Columns[search.ColumnIndex].Entries;
                foreach (var match in search.Matches)
                {
                    if (match < 0 || match >= entries.Length)
                    {
                        violations.Add($"{prefix}Search.Matches holds {match}, out of range [0, {entries.Length}).");
                    }
                }

                if (search.MatchIndex < -1 || search.MatchIndex >= search.Matches.Length
                    || (search.MatchIndex == -1) != search.Matches.IsEmpty)
                {
                    violations.Add($"{prefix}Search.MatchIndex {search.MatchIndex} does not fit {search.Matches.Length} matches.");
                }
            }
        }

        if (pane.Leap is { } leap)
        {
            if (pane.FocusedColumnOrNull?.Filter is null)
            {
                violations.Add(prefix + "has a Leap open but its focused column has no filter.");
            }

            if (pane.FocusedColumn - leap.RootIndex != leap.Trail.Length)
            {
                violations.Add(
                    $"{prefix}Leap walked {leap.Trail.Length} levels from column {leap.RootIndex} but is focused on {pane.FocusedColumn}.");
            }
        }
    }

    /// <summary>
    /// Whether every visible row came from the read, and none appears twice.
    /// </summary>
    /// <remarks>
    /// By instance, not by name: deriving the view carries the same <see cref="Entry"/> objects
    /// across, so reference identity is exact and assumes nothing about names being unique - which
    /// holds for a directory listing but would not for search results gathered from several places.
    /// </remarks>
    private static bool IsSubsetOfAll(Column column)
    {
        var all = column.AllEntries;
        var visible = column.Entries;
        if (visible.Length > all.Length)
        {
            return false;
        }

        // The overwhelmingly common case: nothing narrows or reorders the view, so both are the
        // same array.
        if (all == visible)
        {
            return true;
        }

        var known = new HashSet<Entry>(all.Length, ReferenceEqualityComparer.Instance as IEqualityComparer<Entry>);
        foreach (var entry in all)
        {
            known.Add(entry);
        }

        var seen = new HashSet<Entry>(visible.Length, ReferenceEqualityComparer.Instance as IEqualityComparer<Entry>);
        foreach (var entry in visible)
        {
            if (!known.Contains(entry) || !seen.Add(entry))
            {
                return false;
            }
        }

        return true;
    }
}
