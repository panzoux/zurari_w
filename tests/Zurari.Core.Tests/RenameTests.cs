using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Core.Tests;

/// <summary>Renaming (6e.4): what Core decides before and after the filesystem is asked.</summary>
public class RenameTests
{
    private static readonly Location Here = new Location.RealDirectory(@"C:\here");

    private static AppState With(Location location, int cursor, params Entry[] entries) =>
        AppState.SinglePane([new Column(location, [.. entries], Cursor: cursor, Load: LoadState.Loaded)]);

    private static AppState Editing(out Entry target)
    {
        target = new Entry("notes.txt", EntryKind.File);
        var state = With(Here, 0, target);
        var (editing, _) = Transition.Apply(state, new Msg.RenameRequested(Col(0)));
        return editing;
    }

    [Fact]
    public void Submitting_after_the_column_was_truncated_closes_the_editor_with_a_notice()
    {
        var parent = new Column(
            new Location.RealDirectory(@"C:\"), [new Entry("here", EntryKind.Directory)], Cursor: 0, Load: LoadState.Loaded);
        var child = new Column(Here, [new Entry("notes.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded);
        var two = AppState.SinglePane([parent, child]).WithFocused(p => p with { FocusedColumn = 1 });
        var (editing, _) = Transition.Apply(two, new Msg.RenameRequested(Col(1)));
        Assert.Equal(Col(1), editing.Rename!.At);
        Assert.Empty(editing.CheckInvariants());

        // What actually happens: the user goes back to the parent and the chain is cut at index 0.
        var state = editing.WithFocused(p => p with { Columns = [parent], FocusedColumn = 0 });
        Assert.Empty(state.CheckInvariants());

        var (next, effects) = Transition.Apply(state, new Msg.RenameSubmitted("other.txt"));

        Assert.Null(next.Rename);
        Assert.NotNull(next.Notice);
        Assert.Empty(TestEffects.Of<Effect.RenameEntry>(effects));
    }

    [Fact]
    public void Submitting_after_another_folder_took_the_index_closes_the_editor_with_a_notice()
    {
        var state = Editing(out _);
        var elsewhere = new Column(
            new Location.RealDirectory(@"C:\elsewhere"), [new Entry("notes.txt", EntryKind.File)], Cursor: 0, Load: LoadState.Loaded);
        state = state.WithColumn(Col(0), elsewhere);

        var (next, effects) = Transition.Apply(state, new Msg.RenameSubmitted("other.txt"));

        Assert.Null(next.Rename);
        Assert.NotNull(next.Notice);
        Assert.Empty(TestEffects.Of<Effect.RenameEntry>(effects));
    }

    [Fact]
    public void F2_opens_the_editor_on_the_row_under_the_cursor()
    {
        var state = Editing(out _);

        Assert.NotNull(state.Rename);
        Assert.Equal("notes.txt", state.Rename!.EntryName);
        Assert.Null(state.Rename.Error);
    }

    /// <summary>
    /// The drive pane holds places, not files. Renaming a favorite would mean renaming the folder it
    /// points at, which is not what the row looks like it is offering.
    /// </summary>
    [Theory]
    [InlineData(EntryKind.Header)]
    [InlineData(EntryKind.Drive)]
    public void Rows_that_are_not_files_cannot_be_renamed(EntryKind kind)
    {
        var state = With(Location.Drives.Instance, 0, new Entry("x", kind, Group: EntryGroups.Drives));

        var (next, _) = Transition.Apply(state, new Msg.RenameRequested(Col(0)));

        Assert.Null(next.Rename);
    }

    [Fact]
    public void A_favorite_in_the_drive_pane_cannot_be_renamed_either()
    {
        var state = With(
            Location.Drives.Instance,
            0,
            new Entry(@"C:\work", EntryKind.Directory, Group: EntryGroups.Favorites, IsRemovable: true));

        var (next, _) = Transition.Apply(state, new Msg.RenameRequested(Col(0)));

        Assert.Null(next.Rename);
    }

    [Fact]
    public void Accepting_a_name_asks_the_runtime_to_rename()
    {
        var state = Editing(out _);

        var (next, effects) = Transition.Apply(state, new Msg.RenameSubmitted("readme.txt"));

        Assert.Equal(
            new Effect.RenameEntry(Col(0), Here, "notes.txt", "readme.txt"),
            Assert.Single(TestEffects.Of<Effect.RenameEntry>(effects)));

        // Still open: it closes when the rename actually happened, not when it was asked for.
        Assert.NotNull(next.Rename);
    }

    [Fact]
    public void Surrounding_spaces_are_trimmed()
    {
        var state = Editing(out _);

        var (_, effects) = Transition.Apply(state, new Msg.RenameSubmitted("  readme.txt  "));

        Assert.Equal("readme.txt", Assert.Single(TestEffects.Of<Effect.RenameEntry>(effects)).NewName);
    }

    [Fact]
    public void The_same_name_just_closes_the_editor()
    {
        var state = Editing(out _);

        var (next, effects) = Transition.Apply(state, new Msg.RenameSubmitted("notes.txt"));

        Assert.Null(next.Rename);
        Assert.Empty(TestEffects.Of<Effect.RenameEntry>(effects));
    }

    /// <summary>
    /// What can be answered without touching the disk is answered immediately, and the editor keeps
    /// the text - the thing that needs fixing is what is still on screen.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad:name.txt")]
    [InlineData("bad/name.txt")]
    [InlineData("bad?name.txt")]
    public void A_name_that_cannot_work_is_refused_without_asking_the_filesystem(string name)
    {
        var state = Editing(out _);

        var (next, effects) = Transition.Apply(state, new Msg.RenameSubmitted(name));

        Assert.Empty(TestEffects.Of<Effect.RenameEntry>(effects));
        Assert.NotNull(next.Rename);
        Assert.NotNull(next.Rename!.Error);
    }

    [Fact]
    public void A_refusal_from_the_filesystem_keeps_the_editor_open_with_the_reason()
    {
        var state = Editing(out _);
        var (asked, _) = Transition.Apply(state, new Msg.RenameSubmitted("taken.txt"));

        var (next, _) = Transition.Apply(asked, new Msg.RenameFailed(Col(0), Here, "notes.txt", "taken.txt は既にあります"));

        Assert.NotNull(next.Rename);
        Assert.Equal("taken.txt は既にあります", next.Rename!.Error);
        Assert.Equal("notes.txt", next.Rename.EntryName);
    }

    [Fact]
    public void A_second_attempt_clears_the_previous_complaint()
    {
        var state = Editing(out _);
        var (asked, _) = Transition.Apply(state, new Msg.RenameSubmitted("taken.txt"));
        var (failed, _) = Transition.Apply(asked, new Msg.RenameFailed(Col(0), Here, "notes.txt", "taken.txt は既にあります"));

        var (retry, effects) = Transition.Apply(failed, new Msg.RenameSubmitted("free.txt"));

        Assert.Null(retry.Rename!.Error);
        Assert.Single(TestEffects.Of<Effect.RenameEntry>(effects));
    }

    [Fact]
    public void A_successful_rename_closes_the_editor_and_lands_the_cursor_on_the_new_name()
    {
        var state = Editing(out _);
        var (asked, _) = Transition.Apply(state, new Msg.RenameSubmitted("readme.txt"));

        var (done, effects) = Transition.Apply(asked, new Msg.RenameCompleted(Col(0), Here, "notes.txt", "readme.txt"));

        Assert.Null(done.Rename);
        Assert.Equal(new Reveal("readme.txt", Col(0), Here), done.RevealTarget);
        Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects));

        var (loaded, _) = Transition.Apply(
            done, new Msg.DirectoryLoaded(Col(0), Here, [new Entry("readme.txt", EntryKind.File)]));

        Assert.Equal("readme.txt", loaded.Focused.Columns[0].Entries[loaded.Focused.Columns[0].Cursor].Name);
    }

    /// <summary>Submits a rename of a.txt, gives it up, and opens the editor on b.txt.</summary>
    private static AppState EditingAnotherRow()
    {
        var state = With(Here, 0, new Entry("a.txt", EntryKind.File), new Entry("b.txt", EntryKind.File));
        Msg[] msgs =
        [
            new Msg.RenameRequested(Col(0)),
            new Msg.RenameSubmitted("z.txt"),
            new Msg.RenameCancelled(),
            new Msg.CursorTo(Col(0), 1),
            new Msg.RenameRequested(Col(0)),
        ];
        foreach (var msg in msgs)
        {
            state = Transition.Apply(state, msg).State;
        }

        Assert.Equal("b.txt", state.Rename!.EntryName);
        return state;
    }

    [Fact]
    public void A_late_success_leaves_another_rows_editor_open_and_only_reads_again()
    {
        var state = EditingAnotherRow();

        var (done, effects) = Transition.Apply(state, new Msg.RenameCompleted(Col(0), Here, "a.txt", "z.txt"));

        Assert.Equal(state.Rename, done.Rename);
        Assert.Null(done.RevealTarget);
        Assert.Single(TestEffects.Of<Effect.ReadDirectory>(effects));
    }

    [Fact]
    public void A_late_refusal_is_a_notice_and_not_the_other_editors_error()
    {
        var state = EditingAnotherRow();

        var (next, _) = Transition.Apply(state, new Msg.RenameFailed(Col(0), Here, "a.txt", "z.txt は既にあります"));

        Assert.Equal(state.Rename, next.Rename);
        Assert.Equal("z.txt は既にあります", next.Notice);
    }

    [Fact]
    public void A_refusal_after_the_editor_was_given_up_is_a_notice()
    {
        var state = Editing(out _);
        var (cancelled, _) = Transition.Apply(state, new Msg.RenameCancelled());

        var (next, _) = Transition.Apply(cancelled, new Msg.RenameFailed(Col(0), Here, "notes.txt", "使用中です"));

        Assert.Null(next.Rename);
        Assert.Equal("使用中です", next.Notice);
    }

    [Fact]
    public void Giving_up_changes_nothing()
    {
        var state = Editing(out _);

        var (next, effects) = Transition.Apply(state, new Msg.RenameCancelled());

        Assert.Null(next.Rename);
        Assert.Empty(TestEffects.Of<Effect.RenameEntry>(effects));
    }

    [Fact]
    public void Submitting_with_no_editor_open_does_nothing()
    {
        var state = With(Here, 0, new Entry("notes.txt", EntryKind.File));

        var (next, effects) = Transition.Apply(state, new Msg.RenameSubmitted("x.txt"));

        Assert.Null(next.Rename);
        Assert.Empty(TestEffects.Of<Effect.RenameEntry>(effects));
    }
}
