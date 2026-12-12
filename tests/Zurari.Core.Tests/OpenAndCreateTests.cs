using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Core.Tests;

/// <summary>Opening a file with its default app (6e.6) and making a folder (6e.5).</summary>
public class OpenAndCreateTests
{
    private static readonly Location Here = new Location.RealDirectory(@"C:\here");

    private static AppState With(Location location, params Entry[] entries) =>
        AppState.SinglePane([new Column(location, [.. entries], Cursor: 0, Load: LoadState.Loaded)]);

    [Fact]
    public void Opening_a_file_hands_it_to_whatever_windows_opens_it_with()
    {
        var state = With(Here, new Entry("notes.txt", EntryKind.File));

        var (_, effects) = Transition.Apply(state, new Msg.EnterDirectory(Col(0), 0));

        Assert.Equal(
            new Effect.OpenWithDefaultApp(@"C:\here\notes.txt"),
            Assert.Single(TestEffects.Of<Effect.OpenWithDefaultApp>(effects)));
    }

    /// <summary>A single click selects a file without opening it; that takes a double-click.</summary>
    [Fact]
    public void A_click_selects_a_file_without_opening_it()
    {
        var state = With(Here, new Entry("a.txt", EntryKind.File), new Entry("notes.txt", EntryKind.File));

        var (next, effects) = Transition.Apply(state, new Msg.EnterDirectory(Col(0), 1, FocusChild: false, OpenFile: false));

        Assert.Empty(TestEffects.Of<Effect.OpenWithDefaultApp>(effects));
        Assert.Empty(TestEffects.Of<Effect.MountImage>(effects));
        Assert.Equal(1, next.Focused.Columns[0].Cursor);
    }

    /// <summary>A disc image is opened by becoming a drive, not by launching something.</summary>
    [Fact]
    public void Opening_a_disc_image_mounts_it_instead()
    {
        var state = With(Here, new Entry("ubuntu.iso", EntryKind.File));

        var (_, effects) = Transition.Apply(state, new Msg.EnterDirectory(Col(0), 0));

        Assert.Single(TestEffects.Of<Effect.MountImage>(effects));
        Assert.Empty(TestEffects.Of<Effect.OpenWithDefaultApp>(effects));
    }

    [Fact]
    public void Opening_a_folder_still_enters_it()
    {
        var state = With(Here, new Entry("sub", EntryKind.Directory));

        var (next, effects) = Transition.Apply(state, new Msg.EnterDirectory(Col(0), 0));

        Assert.Empty(TestEffects.Of<Effect.OpenWithDefaultApp>(effects));
        Assert.Equal(2, next.Focused.Columns.Length);
    }

    [Fact]
    public void A_header_opens_nothing()
    {
        var state = With(Location.Drives.Instance, new Entry("ドライブ", EntryKind.Header, Group: EntryGroups.Drives));

        var (_, effects) = Transition.Apply(state, new Msg.EnterDirectory(Col(0), 0));

        Assert.Empty(effects);
    }

    [Fact]
    public void Asking_for_a_new_folder_asks_the_runtime_to_make_one()
    {
        var state = With(Here, new Entry("a.txt", EntryKind.File));

        var (_, effects) = Transition.Apply(state, new Msg.CreateFolderRequested(Col(0)));

        Assert.Equal(new Effect.CreateFolder(Col(0), Here), Assert.Single(TestEffects.Of<Effect.CreateFolder>(effects)));
    }

    [Fact]
    public void At_the_cursor_on_a_folder_the_new_one_goes_inside_it_and_the_cursor_lands_there()
    {
        Location sub = new Location.RealDirectory(@"C:\here\sub");
        var state = With(Here, new Entry("sub", EntryKind.Directory), new Entry("a.txt", EntryKind.File));

        // The folder's column was not open yet, so it opens; the focus waits for the new row.
        var (asked, effects) = Transition.Apply(state, new Msg.CreateFolderAtCursor(Col(0)));
        Assert.Equal(new Effect.CreateFolder(Col(1), sub), Assert.Single(TestEffects.Of<Effect.CreateFolder>(effects)));
        Assert.Equal(new Effect.ReadDirectory(Col(1), sub), Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects)));
        Assert.Equal(sub, asked.Focused.Columns[1].Location);
        Assert.Equal(0, asked.Focused.FocusedColumn);

        // The first read may come back after the folder was made but without it: the cursor still waits.
        var (created, _) = Transition.Apply(asked, new Msg.FolderCreated(Col(1), sub, "新しいフォルダー"));
        var (early, _) = Transition.Apply(created, new Msg.DirectoryLoaded(Col(1), sub, []));
        var (loaded, _) = Transition.Apply(
            early, new Msg.DirectoryLoaded(Col(1), sub, [new Entry("x", EntryKind.Directory), new Entry("新しいフォルダー", EntryKind.Directory)]));

        Assert.Equal(1, loaded.Focused.FocusedColumn);
        Assert.Equal("新しいフォルダー", loaded.Focused.Columns[1].Entries[loaded.Focused.Columns[1].Cursor].Name);
    }

    [Fact]
    public void At_the_cursor_the_open_column_of_the_folder_is_kept()
    {
        Location sub = new Location.RealDirectory(@"C:\here\sub");
        var state = AppState.SinglePane(
            [
                new Column(Here, [new Entry("sub", EntryKind.Directory)], Cursor: 0, Load: LoadState.Loaded),
                new Column(sub, [new Entry("old", EntryKind.Directory)], Cursor: 0, Load: LoadState.Loaded),
            ],
            focusedColumn: 0);

        var (next, effects) = Transition.Apply(state, new Msg.CreateFolderAtCursor(Col(0)));

        Assert.Equal(new Effect.CreateFolder(Col(1), sub), Assert.Single(TestEffects.Of<Effect.CreateFolder>(effects)));
        Assert.Empty(TestEffects.Of<Effect.ReadDirectory>(effects));
        Assert.Equal(LoadState.Loaded, next.Focused.Columns[1].Load);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void At_the_cursor_on_a_file_or_in_an_empty_folder_it_goes_in_the_column_itself(bool empty)
    {
        var state = empty
            ? AppState.SinglePane([new Column(Here, [], Cursor: -1, Load: LoadState.Loaded)])
            : With(Here, new Entry("a.txt", EntryKind.File));

        var (_, effects) = Transition.Apply(state, new Msg.CreateFolderAtCursor(Col(0)));

        Assert.Equal(new Effect.CreateFolder(Col(0), Here), Assert.Single(TestEffects.Of<Effect.CreateFolder>(effects)));
    }

    [Fact]
    public void At_the_cursor_on_a_drive_it_goes_in_the_root_and_on_a_header_or_in_the_bin_it_is_refused()
    {
        var drive = With(Location.Drives.Instance, new Entry(@"D:\", EntryKind.Drive));
        var (_, effects) = Transition.Apply(drive, new Msg.CreateFolderAtCursor(Col(0)));
        Assert.Equal(
            new Effect.CreateFolder(Col(1), new Location.RealDirectory(@"D:\")),
            Assert.Single(TestEffects.Of<Effect.CreateFolder>(effects)));

        AppState[] refused =
        [
            With(Location.Drives.Instance, new Entry("ドライブ", EntryKind.Header, Group: EntryGroups.Drives)),
            With(Location.RecycleBin.Instance, new Entry(@"C:\$Recycle.Bin\S-1\$R1", EntryKind.Directory)),
        ];
        foreach (var state in refused)
        {
            var (next, none) = Transition.Apply(state, new Msg.CreateFolderAtCursor(Col(0)));
            Assert.Empty(TestEffects.Of<Effect.CreateFolder>(none));
            Assert.NotNull(next.Notice);
        }
    }

    /// <summary>
    /// The drive pane holds places rather than files, and the recycle bin is not somewhere to put
    /// things. Both say so instead of failing silently.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Somewhere_that_cannot_hold_a_folder_says_so(bool bin)
    {
        var state = With(bin ? Location.RecycleBin.Instance : Location.Drives.Instance);

        var (next, effects) = Transition.Apply(state, new Msg.CreateFolderRequested(Col(0)));

        Assert.Empty(TestEffects.Of<Effect.CreateFolder>(effects));
        Assert.NotNull(next.Notice);
    }

    [Fact]
    public void A_created_folder_is_read_back_and_the_cursor_lands_on_it()
    {
        var state = With(Here, new Entry("a.txt", EntryKind.File));

        var (asked, effects) = Transition.Apply(state, new Msg.FolderCreated(Col(0), Here, "新しいフォルダー"));

        Assert.Equal(new Reveal("新しいフォルダー", Col(0), Here), asked.RevealTarget);
        Assert.Equal(LoadState.Loading, asked.Focused.Columns[0].Load);
        Assert.Equal(new Effect.ReadDirectory(Col(0), Here), Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects)));

        var (loaded, _) = Transition.Apply(
            asked,
            new Msg.DirectoryLoaded(Col(0), Here, [new Entry("新しいフォルダー", EntryKind.Directory), new Entry("a.txt", EntryKind.File)]));

        Assert.Equal("新しいフォルダー", loaded.Focused.Columns[0].Entries[loaded.Focused.Columns[0].Cursor].Name);
        Assert.Null(loaded.RevealTarget);
    }

    /// <summary>
    /// A report about a column that has since gone somewhere else is stale, and acting on it would
    /// yank the user back to where they no longer are.
    /// </summary>
    [Fact]
    public void A_report_for_a_column_that_moved_on_is_ignored()
    {
        var state = With(new Location.RealDirectory(@"C:\elsewhere"), new Entry("a.txt", EntryKind.File));

        var (next, effects) = Transition.Apply(state, new Msg.FolderCreated(Col(0), Here, "新しいフォルダー"));

        Assert.Empty(effects);
        Assert.Null(next.RevealTarget);
    }
}
