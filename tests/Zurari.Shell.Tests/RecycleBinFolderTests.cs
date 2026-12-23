using Zurari.Core;
using Zurari.Shell;

namespace Zurari.Shell.Tests;

/// <summary>
/// Touches the real shell. Asserts what is true regardless of what is in the bin on this machine -
/// a listing that depends on the tester's recycle bin would be a coin toss.
/// </summary>
[Collection(SharedRecycleBin.Name)]
public class RecycleBinFolderTests
{
    [Fact]
    public void Query_returns_plausible_totals_without_throwing()
    {
        var summary = RecycleBinFolder.Query();

        Assert.True(summary.ItemCount >= 0);
        Assert.True(summary.TotalBytes >= 0);

        // An empty bin has no size; a non-empty one generally does. Stated as an implication so the
        // test holds either way.
        if (summary.ItemCount == 0)
        {
            Assert.Equal(0, summary.TotalBytes);
        }
    }

    [Fact]
    public void Enumerate_returns_a_usable_list_without_throwing()
    {
        var names = RecycleBinFolder.Enumerate();

        Assert.NotNull(names);
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
    }

    /// <summary>
    /// The two use entirely different shell APIs, so agreement is real evidence the enumeration is
    /// talking to the bin rather than quietly returning nothing.
    /// </summary>
    /// <remarks>
    /// Stated as "non-empty implies at least one row" rather than an exact count, so a deletion
    /// landing between the two calls cannot make it flake. The empty case is asserted exactly,
    /// because that direction is where a silently-failing enumeration would hide.
    /// </remarks>
    [Fact]
    public void Enumerate_agrees_with_Query_on_whether_anything_is_there()
    {
        var summary = RecycleBinFolder.Query();
        var names = RecycleBinFolder.Enumerate();

        if (summary.ItemCount == 0)
        {
            Assert.Empty(names);
        }
        else
        {
            Assert.NotEmpty(names);
        }
    }

    [Fact]
    public void Repeated_enumeration_does_not_leak_or_change_its_answer()
    {
        // Each pass releases its COM objects; a mistake there shows up as a later pass returning
        // fewer items than the shell says are in there.
        //
        // Compared against SHQueryRecycleBin rather than against the previous pass. The bin belongs
        // to the machine and anything may put something in it mid-run - between the count and the
        // listing too, so it is counted on both sides and the listing must fall between.
        for (var pass = 0; pass < 3; pass++)
        {
            var before = RecycleBinFolder.Query().ItemCount;
            var listed = RecycleBinFolder.Enumerate().Count;
            var after = RecycleBinFolder.Query().ItemCount;

            Assert.InRange(listed, Math.Min(before, after), Math.Max(before, after));
        }
    }

    /// <summary>
    /// A bin row's name is something the shell can resolve, which is what the context menu needs.
    /// </summary>
    /// <remarks>
    /// The original path cannot serve: it stopped existing when the item was deleted, so
    /// SHParseDisplayName fails on it and ShellContextMenu.Show bails before drawing anything. That
    /// is exactly why right-clicking a deleted item did nothing. The parsing name resolves, so the
    /// menu - including Restore - can be built from it.
    /// </remarks>
    [Fact]
    public void A_parsing_name_resolves_where_the_original_path_no_longer_can()
    {
        var items = RecycleBinFolder.EnumerateParsingNames();
        if (items.Count == 0)
        {
            return; // nothing deleted on this machine; nothing to resolve.
        }

        var item = items[0];

        Assert.True(ShellContextMenuTestAccess.CanResolve(item.Parsing), "the parsing name must resolve");
        Assert.False(
            ShellContextMenuTestAccess.CanResolve(item.Original),
            "the original path must NOT resolve - if it did, this whole indirection would be pointless");
    }

    /// <summary>
    /// The bin row itself has to be nameable too, or its context menu - the only place ゴミ箱を空にする
    /// lives - cannot be built. It has no filesystem path, so the CLSID is the whole answer.
    /// </summary>
    [Fact]
    public void The_bin_itself_resolves_by_its_shell_name()
    {
        Assert.NotNull(Location.RecycleBin.Instance.ShellParsingName);
        Assert.True(
            ShellContextMenuTestAccess.CanResolve(Location.RecycleBin.Instance.ShellParsingName!),
            "the recycle bin's own parsing name must resolve");
    }
}
