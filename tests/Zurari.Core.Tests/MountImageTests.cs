using System.Collections.Immutable;
using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Core.Tests;

/// <summary>
/// Opening a disc image mounts it. Taking it back out is the shell context menu's 取り出し - see the
/// roadmap for why there is no key of our own for that.
/// </summary>
public class MountImageTests
{
    private static AppState With(params Column[] columns) =>
        AppState.SinglePane([.. columns]);

    private static Column DrivePane(int cursor, params Entry[] rows) =>
        new(Location.Drives.Instance, [.. rows], Cursor: cursor, Load: LoadState.Loaded);

    private static readonly Entry Optical =
        new(@"E:\", EntryKind.Drive, Group: EntryGroups.Drives, DisplayName: "BD-ROM ドライブ (E:)");

    private static readonly Entry Fixed =
        new(@"C:\", EntryKind.Drive, Group: EntryGroups.Drives, DisplayName: "Windows (C:)");

    [Fact]
    public void Opening_an_iso_asks_the_shell_to_mount_it()
    {
        var column = new Column(
            new Location.RealDirectory(@"D:\images"),
            [new Entry("ubuntu.iso", EntryKind.File)],
            Cursor: 0,
            Load: LoadState.Loaded);

        var (_, effects) = Transition.Apply(With(column), new Msg.EnterDirectory(Col(0), 0));

        Assert.Equal(
            new Effect.MountImage(@"D:\images\ubuntu.iso"),
            Assert.Single(TestEffects.Of<Effect.MountImage>(effects)));
    }

    /// <summary>
    /// Case-insensitively, because Windows filenames are - and an image named in capitals is common
    /// enough that missing it would look like the feature simply does not work.
    /// </summary>
    [Theory]
    [InlineData("UBUNTU.ISO", true)]
    [InlineData("disc.iso", true)]
    [InlineData("notes.txt", false)]
    [InlineData("disk.vhdx", false)]
    [InlineData("isometric.png", false)]
    public void Only_an_iso_mounts(string name, bool mounts)
    {
        var column = new Column(
            new Location.RealDirectory(@"D:\images"),
            [new Entry(name, EntryKind.File)],
            Cursor: 0,
            Load: LoadState.Loaded);

        var (_, effects) = Transition.Apply(With(column), new Msg.EnterDirectory(Col(0), 0));

        Assert.Equal(mounts, TestEffects.Of<Effect.MountImage>(effects).Count > 0);
    }

    [Fact]
    public void A_notice_goes_away_once_the_cursor_moves_on()
    {
        var column = new Column(
            new Location.RealDirectory(@"C:\"),
            [new Entry("a.txt", EntryKind.File), new Entry("b.txt", EntryKind.File)],
            Cursor: 0,
            Load: LoadState.Loaded);
        var (withNotice, _) = Transition.Apply(With(column), new Msg.NoticeRaised("何か"));
        Assert.Equal("何か", withNotice.Notice);

        var (moved, _) = Transition.Apply(withNotice, new Msg.CursorDown(Col(0)));

        Assert.Null(moved.Notice);
    }

    [Fact]
    public void A_notice_goes_away_on_the_next_key_even_when_the_cursor_stays()
    {
        var column = new Column(new Location.RealDirectory(@"C:\"), [new Entry("a.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded);
        var (withNotice, _) = Transition.Apply(With(column), new Msg.NoticeRaised("見つかりません"));

        var (dismissed, effects) = Transition.Apply(withNotice, new Msg.DismissNotice());

        Assert.Null(dismissed.Notice);
        Assert.Empty(effects);
        var quiet = With(column);
        Assert.Same(quiet, Transition.Apply(quiet, new Msg.DismissNotice()).State);
    }

    [Fact]
    public void A_mounted_image_re_reads_the_drive_pane_and_waits_to_reveal_the_new_drive()
    {
        var state = With(DrivePane(0, Fixed));

        var (next, effects) = Transition.Apply(state, new Msg.ImageMounted(@"E:\"));

        Assert.Equal(new Reveal(@"E:\", null, Location.Drives.Instance), next.RevealTarget);
        Assert.Equal(LoadState.Loading, next.Focused.Columns[0].Load);
        Assert.Equal(
            new Effect.ReadDirectory(Col(0), Location.Drives.Instance),
            Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects)));
    }

    [Fact]
    public void The_cursor_lands_on_the_new_drive_when_its_row_arrives()
    {
        var (waiting, _) = Transition.Apply(With(DrivePane(0, Fixed)), new Msg.ImageMounted(@"E:\"));

        var (loaded, _) = Transition.Apply(
            waiting,
            new Msg.DirectoryLoaded(Col(0), Location.Drives.Instance, [Fixed, Optical]));

        Assert.Equal(1, loaded.Focused.Columns[0].Cursor);
        Assert.Equal(@"E:\", loaded.Focused.Columns[0].Entries[loaded.Focused.Columns[0].Cursor].Name);

        // Consumed, so an unrelated listing arriving later does not move the cursor again.
        Assert.Null(loaded.RevealTarget);
    }

    /// <summary>Opening the drive is the user's next move, not ours - see the plan's 6d notes.</summary>
    [Fact]
    public void Mounting_does_not_descend_into_the_new_drive()
    {
        var (waiting, _) = Transition.Apply(With(DrivePane(0, Fixed)), new Msg.ImageMounted(@"E:\"));

        var (loaded, _) = Transition.Apply(
            waiting,
            new Msg.DirectoryLoaded(Col(0), Location.Drives.Instance, [Fixed, Optical]));

        Assert.Equal(0, loaded.Focused.FocusedColumn);
    }

    [Fact]
    public void A_listing_without_the_awaited_row_leaves_the_target_waiting()
    {
        var (waiting, _) = Transition.Apply(With(DrivePane(0, Fixed)), new Msg.ImageMounted(@"E:\"));

        var (loaded, _) = Transition.Apply(
            waiting,
            new Msg.DirectoryLoaded(Col(0), Location.Drives.Instance, [Fixed]));

        Assert.Equal(new Reveal(@"E:\", null, Location.Drives.Instance), loaded.RevealTarget);
    }
}
