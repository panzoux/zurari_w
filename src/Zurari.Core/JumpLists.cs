using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>What a <see cref="PickerState"/> lists, and so what confirming it does.</summary>
public enum PickerKind
{
    /// <summary><c>b</c>: the drive pane's places (favorites and pins). Confirming jumps there.</summary>
    Bookmarks,

    /// <summary><c>h</c>: the folders visited this session, newest first. Confirming jumps there.</summary>
    History,

    /// <summary>
    /// <c>c</c> / <c>m</c> with one pane: places, then history. Confirming copies or moves
    /// <see cref="PickerState.Transfer"/> there.
    /// </summary>
    Destination,

    /// <summary>Ctrl+Shift+A: every tab in bar order. Confirming switches to it, Delete closes it.</summary>
    Tabs,
}

/// <summary>One row of a picker.</summary>
/// <param name="Path">The folder it stands for; for a split tab, both folders, only shown and matched.</param>
/// <param name="Label">What the row reads as - a place's name, or the path itself for history.</param>
/// <param name="Tab">For <see cref="PickerKind.Tabs"/>: the tab the row stands for.</param>
public sealed record PickerItem(string Path, string Label, TabId? Tab = null)
{
    /// <summary>What the filter is matched against: the label and the path, so either can be typed.</summary>
    public string MatchText => string.Equals(Label, Path, StringComparison.Ordinal) ? Path : Label + " " + Path;
}

/// <summary>The copy or move a destination picker is choosing a folder for.</summary>
/// <param name="From">The column the sources were taken from; the job reports back there.</param>
/// <param name="Sources">Full paths to copy or move.</param>
/// <param name="IsMove">Move rather than copy.</param>
public sealed record TransferRequest(ColumnRef From, ImmutableArray<string> Sources, bool IsMove);

/// <summary>
/// An open list picker (7c): a filterable list of folders to go to or to copy into. Belongs to the app
/// rather than a pane, like a rename, and remembers the pane it acts on.
/// </summary>
/// <param name="Pane">The pane a jump goes to.</param>
/// <param name="Kind">What is listed.</param>
/// <param name="Items">Everything listed, in order.</param>
public sealed record PickerState(PaneId Pane, PickerKind Kind, ImmutableArray<PickerItem> Items)
{
    /// <summary>The filter typed so far (AND segments, migemo).</summary>
    public NameQuery Query { get; init; } = NameQuery.Empty;

    /// <summary>Indices into <see cref="Items"/> that pass <see cref="Query"/>, in order.</summary>
    public ImmutableArray<int> Visible { get; init; } = [];

    /// <summary>Index into <see cref="Visible"/> of the highlighted row; -1 exactly when nothing is visible.</summary>
    public int Cursor { get; init; } = -1;

    /// <summary>For <see cref="PickerKind.Destination"/>: what is being copied or moved.</summary>
    public TransferRequest? Transfer { get; init; }

    /// <summary>The highlighted item, or <c>null</c>.</summary>
    public PickerItem? Selected => Cursor >= 0 && Cursor < Visible.Length ? Items[Visible[Cursor]] : null;

    /// <summary>A picker over <paramref name="items"/> with nothing typed: everything visible, the first highlighted.</summary>
    public static PickerState Open(PaneId pane, PickerKind kind, ImmutableArray<PickerItem> items)
    {
        var all = ImmutableArray.CreateBuilder<int>(items.Length);
        for (var i = 0; i < items.Length; i++)
        {
            all.Add(i);
        }

        return new PickerState(pane, kind, items) { Visible = all.MoveToImmutable(), Cursor = items.IsEmpty ? -1 : 0 };
    }

    /// <summary>
    /// This picker filtered by <paramref name="query"/>. <paramref name="resetCursor"/> (the text
    /// changed) highlights the first row; otherwise (a late migemo pattern) the highlighted item stays
    /// highlighted when it is still visible.
    /// </summary>
    public PickerState Filtered(NameQuery query, bool resetCursor)
    {
        ArgumentNullException.ThrowIfNull(query);
        var selected = Selected;
        var visible = ImmutableArray.CreateBuilder<int>();
        for (var i = 0; i < Items.Length; i++)
        {
            if (query.IsEmpty || query.Match(Items[i].MatchText) != MatchTier.None)
            {
                visible.Add(i);
            }
        }

        var rows = visible.ToImmutable();
        var cursor = rows.IsEmpty ? -1 : 0;
        if (!resetCursor && selected is not null)
        {
            for (var v = 0; v < rows.Length; v++)
            {
                if (ReferenceEquals(Items[rows[v]], selected))
                {
                    cursor = v;
                    break;
                }
            }
        }

        return this with { Query = query, Visible = rows, Cursor = cursor };
    }
}

/// <summary>The address bar (Ctrl+L, or a click on a pane's path) being typed.</summary>
/// <param name="Pane">The pane a jump goes to.</param>
/// <param name="Text">The text so far.</param>
/// <param name="Select">
/// Opened from a pane's path, which is that of the item under the cursor: Enter puts the cursor on
/// the folder typed instead of going into it, so the path shown afterwards is the one typed - and
/// that folder is where <c>c</c> / <c>m</c> from the other pane go.
/// </param>
public sealed record AddressState(PaneId Pane, string Text, bool Select = false);
