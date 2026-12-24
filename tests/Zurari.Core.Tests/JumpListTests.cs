using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Zurari.Core;

namespace Zurari.Core.Tests;

/// <summary>7c: history, the list picker, the address bar and the chain a jump builds.</summary>
public class JumpListTests
{
    private static Entry Dir(string name) => new(name, EntryKind.Directory);

    private static Entry Place(string path, string label, string group) =>
        new(path, EntryKind.Directory, SizeBytes: -1, Group: group, Target: new Location.RealDirectory(path), DisplayName: label);

    private static Column Drives(params Entry[] extra)
    {
        var entries = ImmutableArray.CreateBuilder<Entry>();
        entries.Add(new Entry("お気に入り", EntryKind.Header, Group: EntryGroups.Favorites));
        entries.Add(Place(@"C:\Users\u\Downloads", "ダウンロード", EntryGroups.Favorites));
        entries.AddRange(extra);
        entries.Add(new Entry("ドライブ", EntryKind.Header, Group: EntryGroups.Drives));
        entries.Add(new Entry(@"C:\", EntryKind.Drive, Group: EntryGroups.Drives));
        entries.Add(new Entry(@"D:\", EntryKind.Drive, Group: EntryGroups.Drives));
        return new Column(Location.Drives.Instance, entries.ToImmutable(), Cursor: 1, Load: LoadState.Loaded);
    }

    private static Column Folder(string path, int cursor, params Entry[] entries) =>
        new(new Location.RealDirectory(path), [.. entries], Cursor: cursor, Load: LoadState.Loaded);

    /// <summary>Drive list, C:\, C:\Users - focus on C:\Users with the cursor on "u".</summary>
    private static AppState InUsers() => AppState.SinglePane(
        [
            Drives(Place(@"\\nas\share", "nas", EntryGroups.Pinned)),
            Folder(@"C:\", 0, Dir("Users"), Dir("Windows")),
            Folder(@"C:\Users", 0, Dir("u"), Dir("Public")),
        ],
        focusedColumn: 2);

    private static AppState Apply(AppState state, params Msg[] msgs)
    {
        foreach (var msg in msgs)
        {
            state = Transition.Apply(state, msg).State;
            Assert.Empty(state.CheckInvariants());
        }

        return state;
    }

    // ---- History -------------------------------------------------------------------------------

    [Fact]
    public void Moving_focus_into_and_out_of_folders_records_them_newest_first()
    {
        var state = Apply(InUsers(), new Msg.GoToParent(new ColumnRef(new PaneId(0), 2)));
        Assert.Equal([@"C:\"], state.History);

        state = Apply(state, new Msg.FocusColumn(new ColumnRef(new PaneId(0), 2)));
        Assert.Equal([@"C:\Users", @"C:\"], state.History);
    }

    [Fact]
    public void Moving_the_cursor_within_a_column_records_nothing()
    {
        var state = Apply(InUsers(), new Msg.CursorDown(new ColumnRef(new PaneId(0), 2)));

        Assert.Empty(state.History);
    }

    [Fact]
    public void A_revisit_moves_to_the_front_without_duplicating_ignoring_case()
    {
        var state = AppState.Initial.RecordVisit(@"C:\a").RecordVisit(@"C:\b").RecordVisit(@"c:\A");

        Assert.Equal([@"c:\A", @"C:\b"], state.History);
    }

    [Fact]
    public void History_is_capped()
    {
        var state = AppState.Initial;
        for (var i = 0; i < AppState.MaxHistory + 10; i++)
        {
            state = state.RecordVisit($@"C:\d{i}");
        }

        Assert.Equal(AppState.MaxHistory, state.History.Length);
        Assert.Equal($@"C:\d{AppState.MaxHistory + 9}", state.History[0]);
        Assert.Empty(state.CheckInvariants());
    }

    // ---- Picker --------------------------------------------------------------------------------

    [Fact]
    public void B_lists_the_favorites_and_pins_of_the_drive_pane()
    {
        var state = Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks));

        var picker = Assert.IsType<PickerState>(state.Picker);
        Assert.Equal(PickerKind.Bookmarks, picker.Kind);
        Assert.Equal(
            [new PickerItem(@"C:\Users\u\Downloads", "ダウンロード"), new PickerItem(@"\\nas\share", "nas")],
            picker.Items);
        Assert.Equal(0, picker.Cursor);
    }

    [Fact]
    public void An_empty_list_is_a_notice_not_a_picker()
    {
        var (state, _) = Transition.Apply(InUsers(), new Msg.OpenPicker(PickerKind.History));

        Assert.Null(state.Picker);
        Assert.Equal("履歴がありません", state.Notice);
    }

    [Fact]
    public void History_lists_newest_first()
    {
        var state = Apply(InUsers() with { History = [@"C:\new", @"C:\old"] }, new Msg.OpenPicker(PickerKind.History));

        Assert.Equal([@"C:\new", @"C:\old"], ItemPaths(state.Picker!));
    }

    [Fact]
    public void Typing_filters_by_label_or_path_with_and_segments()
    {
        var state = Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks), new Msg.PickerTextChanged("down users"));

        var picker = state.Picker!;
        Assert.Equal([0], picker.Visible);
        Assert.Equal("ダウンロード", picker.Selected!.Label);

        state = Apply(state, new Msg.PickerTextChanged("nas"));
        Assert.Equal(@"\\nas\share", state.Picker!.Selected!.Path);

        state = Apply(state, new Msg.PickerTextChanged("zzz"));
        Assert.Equal(-1, state.Picker!.Cursor);
        Assert.Null(state.Picker.Selected);
    }

    [Fact]
    public void Typing_asks_for_migemo_and_a_late_pattern_joins_the_list()
    {
        var (typed, effects) = Transition.Apply(
            Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks)), new Msg.PickerTextChanged("daun"));
        Assert.Equal("daun", Assert.Single(TestEffects.Of<Effect.ExpandMigemo>(effects)).Word);
        Assert.Empty(typed.Picker!.Visible);

        var state = Apply(typed, new Msg.MigemoExpanded("daun", new Regex("ダウン", NameQuery.PatternOptions)));

        Assert.Equal("ダウンロード", state.Picker!.Selected!.Label);
    }

    [Fact]
    public void Steps_stop_at_the_ends()
    {
        var state = Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks), new Msg.PickerStep(-1));
        Assert.Equal(0, state.Picker!.Cursor);

        state = Apply(state, new Msg.PickerStep(5));
        Assert.Equal(1, state.Picker!.Cursor);

        state = Apply(state, new Msg.PickerSelect(0));
        Assert.Equal(0, state.Picker!.Cursor);
    }

    [Fact]
    public void Confirming_closes_and_asks_the_runtime_to_resolve_the_path()
    {
        var opened = Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks), new Msg.PickerStep(1));

        var (state, effects) = Transition.Apply(opened, new Msg.PickerConfirm());

        Assert.Null(state.Picker);
        var resolve = Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects));
        Assert.Equal(new PaneId(0), resolve.Pane);
        Assert.Equal(@"\\nas\share", resolve.Path);
    }

    [Fact]
    public void Cancelling_closes_and_does_nothing()
    {
        var (state, effects) = Transition.Apply(
            Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks)), new Msg.PickerCancel());

        Assert.Null(state.Picker);
        Assert.Empty(effects);
    }

    [Fact]
    public void A_picker_does_not_open_over_a_search_and_a_search_does_not_open_over_a_picker()
    {
        var searching = Apply(InUsers(), new Msg.BeginSearch(), new Msg.OpenPicker(PickerKind.Bookmarks));
        Assert.Null(searching.Picker);

        var picking = Apply(InUsers(), new Msg.OpenPicker(PickerKind.Bookmarks), new Msg.BeginSearch(), new Msg.BeginAddress());
        Assert.Null(picking.Focused.Search);
        Assert.Null(picking.Address);
    }

    // ---- Destination picker --------------------------------------------------------------------

    private static AppState InWork() => AppState.SinglePane(
        [
            Drives(),
            Folder(@"C:\", 0, Dir("work")),
            Folder(@"C:\work", 0, new Entry("report.pdf", EntryKind.File)),
        ],
        focusedColumn: 2) with
    {
        History = [@"C:\work", @"D:\photos"],
    };

    [Fact]
    public void Copy_with_one_pane_offers_places_then_history_without_the_source_folder()
    {
        var state = Apply(InWork(), new Msg.CopyToOtherPane(IsMove: true));

        var picker = state.Picker!;
        Assert.Equal(PickerKind.Destination, picker.Kind);
        Assert.Equal([@"C:\Users\u\Downloads", @"D:\photos"], ItemPaths(picker));
        Assert.Equal([@"C:\work\report.pdf"], picker.Transfer!.Sources);
        Assert.True(picker.Transfer.IsMove);
    }

    [Fact]
    public void Confirming_a_destination_starts_the_job_there()
    {
        var picking = Apply(InWork(), new Msg.CopyToOtherPane(IsMove: false), new Msg.PickerStep(1));

        var (state, effects) = Transition.Apply(picking, new Msg.PickerConfirm());

        Assert.Null(state.Picker);
        var job = Assert.Single(TestEffects.Of<Effect.RunFileJob>(effects));
        Assert.Equal(@"D:\photos", job.DestDir);
        Assert.Equal([@"C:\work\report.pdf"], job.Sources);
        Assert.Equal(JobKind.Copy, job.Kind);
    }

    // ---- Address bar ---------------------------------------------------------------------------

    [Fact]
    public void Ctrl_L_starts_from_the_focused_folder_and_enter_resolves_it_relative_to_it()
    {
        var state = Apply(InUsers(), new Msg.BeginAddress());
        Assert.Equal(new AddressState(new PaneId(0), @"C:\Users"), state.Address);

        state = Apply(state, new Msg.AddressTextChanged(@"  ..\Windows "));
        var (closed, effects) = Transition.Apply(state, new Msg.EndAddress(Submit: true));

        Assert.Null(closed.Address);
        var resolve = Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects));
        Assert.Equal(@"..\Windows", resolve.Path);
        Assert.Equal(@"C:\Users", resolve.BaseDirectory);
    }

    [Theory]
    [InlineData(false, @"C:\x")]
    [InlineData(true, "   ")]
    public void Esc_or_a_blank_address_goes_nowhere(bool submit, string text)
    {
        var state = Apply(InUsers(), new Msg.BeginAddress(), new Msg.AddressTextChanged(text));

        var (closed, effects) = Transition.Apply(state, new Msg.EndAddress(submit));

        Assert.Null(closed.Address);
        Assert.Empty(effects);
    }

    [Fact]
    public void A_clicked_path_is_the_item_under_that_panes_cursor_and_enter_selects_what_is_typed()
    {
        var state = Apply(InUsers(), new Msg.BeginPathEdit(new PaneId(0)));
        Assert.Equal(new AddressState(new PaneId(0), @"C:\Users\u", Select: true), state.Address);

        var (_, effects) = Transition.Apply(state, new Msg.EndAddress(Submit: true));
        Assert.True(Assert.Single(TestEffects.Of<Effect.ResolveJump>(effects)).Select);

        // Already editing, or no such pane: nothing opens.
        Assert.Same(state, Transition.Apply(state, new Msg.BeginPathEdit(new PaneId(0))).State);
        Assert.Null(Apply(InUsers(), new Msg.BeginPathEdit(new PaneId(7))).Address);
    }

    [Theory]
    [InlineData(@"C:\Users\Public", 2, "Public")]
    [InlineData(@"C:\Users\u", 2, "u")]
    [InlineData(@"C:\Windows", 1, "Windows")]
    public void A_selecting_jump_puts_the_cursor_on_the_folder_and_shows_its_contents_beside_it(
        string path, int focused, string cursor)
    {
        var state = Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), path, null, Select: true));

        Assert.Equal(focused, state.Focused.FocusedColumn);
        Assert.Equal(cursor, state.Focused.Columns[focused].CursorName);
        Assert.Equal(new Location.RealDirectory(path), state.Focused.Columns[focused + 1].Location);
    }

    [Fact]
    public void A_selecting_jump_waits_for_the_parents_listing_and_enters_a_root_without_a_row()
    {
        var state = Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"C:\Windows\Fonts\x", null, Select: true));
        var parent = state.Focused.FocusedRef;
        Assert.Equal(new Location.RealDirectory(@"C:\Windows\Fonts"), state.Focused.FocusedColumnOrNull!.Location);

        state = Apply(state, new Msg.DirectoryLoaded(
            parent, new Location.RealDirectory(@"C:\Windows\Fonts"), [Dir("a"), Dir("x")]));
        Assert.Equal("x", state.Focused.FocusedColumnOrNull!.CursorName);
        Assert.Equal(new Location.RealDirectory(@"C:\Windows\Fonts\x"), state.Focused.Columns[parent.Index + 1].Location);

        // A drive's own row takes the cursor.
        state = Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"D:\", null, Select: true));
        Assert.Equal((0, @"D:\"), (state.Focused.FocusedColumn, state.Focused.Columns[0].CursorName));

        // The drive list here has no Q:\ row, so the cursor cannot stand on it.
        state = Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"Q:\", null, Select: true));
        Assert.Equal(new Location.RealDirectory(@"Q:\"), state.Focused.FocusedColumnOrNull!.Location);
    }

    // ---- Jumping -------------------------------------------------------------------------------

    [Fact]
    public void A_jump_builds_the_chain_and_reads_only_what_is_new()
    {
        var (state, effects) = Transition.Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"C:\Users\u\Documents", null));

        Assert.Empty(state.CheckInvariants());
        var pane = state.Focused;
        Assert.Equal(
            [null, @"C:\", @"C:\Users", @"C:\Users\u", @"C:\Users\u\Documents"],
            Paths(pane.Columns));
        Assert.Equal(4, pane.FocusedColumn);

        // The kept columns' cursors point down the chain at once; the new ones learn it on load.
        Assert.Equal(@"C:\", pane.Columns[0].CursorName);
        Assert.Equal("Users", pane.Columns[1].CursorName);
        Assert.Equal("u", pane.Columns[2].CursorName);
        Assert.Equal("Documents", state.RecallCursor(new Location.RealDirectory(@"C:\Users\u")));

        var reads = TestEffects.Of<Effect.ReadDirectory>(effects);
        Assert.Equal(
            [@"C:\Users\u", @"C:\Users\u\Documents"],
            [.. ConvertPaths(reads)]);
        Assert.Equal(@"C:\Users\u\Documents", state.History[0]);
    }

    [Fact]
    public void The_new_ancestor_gets_its_cursor_when_it_loads()
    {
        var (jumped, _) = Transition.Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"C:\Users\u\Documents", null));

        var at = new ColumnRef(new PaneId(0), 3);
        var state = Apply(
            jumped,
            new Msg.DirectoryLoaded(at, new Location.RealDirectory(@"C:\Users\u"), [Dir("Desktop"), Dir("Documents")]));

        Assert.Equal("Documents", state.Focused.Columns[3].CursorName);
        Assert.Equal(4, state.Focused.FocusedColumn);
    }

    [Fact]
    public void A_jump_before_the_drive_list_has_loaded_still_lands_the_drive_cursor()
    {
        var state = Apply(AppState.Initial, new Msg.Refresh());
        var id = state.Focused.Id;
        state = Apply(state, new Msg.JumpResolved(id, @"C:\", null));

        var drives = Drives();
        state = Apply(state, new Msg.DirectoryLoaded(new ColumnRef(id, 0), Location.Drives.Instance, drives.AllEntries));

        Assert.Equal(@"C:\", state.Focused.Columns[0].CursorName);
    }

    [Fact]
    public void A_file_puts_the_cursor_on_it()
    {
        var (state, _) = Transition.Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"C:\Users", "Public"));

        Assert.Equal(2, state.Focused.FocusedColumn);
        Assert.Equal("Public", state.Focused.Columns[2].CursorName);
    }

    [Fact]
    public void A_jump_to_a_sibling_keeps_the_parents()
    {
        var (state, effects) = Transition.Apply(InUsers(), new Msg.JumpResolved(new PaneId(0), @"C:\Windows", null));

        Assert.Equal([null, @"C:\", @"C:\Windows"], Paths(state.Focused.Columns));
        Assert.Equal("Windows", state.Focused.Columns[1].CursorName);
        Assert.Equal([@"C:\Windows"], [.. ConvertPaths(TestEffects.Of<Effect.ReadDirectory>(effects))]);
    }

    [Fact]
    public void A_jump_closes_a_leap_on_that_pane()
    {
        var leaping = Apply(InUsers(), new Msg.BeginLeap(), new Msg.LeapTextChanged("pu"));

        var state = Apply(leaping, new Msg.JumpResolved(new PaneId(0), @"D:\", null));

        Assert.Null(state.Focused.Leap);
        Assert.Equal([null, @"D:\"], Paths(state.Focused.Columns));
    }

    [Fact]
    public void A_jump_for_a_closed_pane_is_ignored()
    {
        var state = InUsers();

        var (next, effects) = Transition.Apply(state, new Msg.JumpResolved(new PaneId(7), @"C:\", null));

        Assert.Same(state, next);
        Assert.Empty(effects);
    }

    [Fact]
    public void A_failed_jump_is_a_notice_and_leaves_the_history()
    {
        var state = InUsers() with { History = [@"C:\gone", @"C:\here"] };

        var (next, _) = Transition.Apply(state, new Msg.JumpFailed(state.Focused.Id, @"c:\GONE", "見つかりません: c:\\GONE"));

        Assert.Equal([@"C:\here"], next.History);
        Assert.Contains("履歴から削除しました", next.Notice);
    }

    [Fact]
    public void Closing_the_pane_a_picker_aims_at_closes_the_picker()
    {
        var split = Apply(InUsers(), new Msg.ToggleSplit());
        var bottom = split.Panes[1].Id;
        var picking = Apply(split, new Msg.FocusPane(bottom), new Msg.OpenPicker(PickerKind.Bookmarks));
        Assert.Equal(bottom, picking.Picker!.Pane);

        var state = Apply(picking, new Msg.FocusPane(split.Panes[0].Id), new Msg.ToggleSplit());

        Assert.Null(state.Picker);
    }

    private static string[] ItemPaths(PickerState picker)
    {
        var paths = new string[picker.Items.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            paths[i] = picker.Items[i].Path;
        }

        return paths;
    }

    private static string?[] Paths(ImmutableArray<Column> columns)
    {
        var paths = new string?[columns.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            paths[i] = columns[i].Location.FilesystemPath;
        }

        return paths;
    }

    private static List<string?> ConvertPaths(IEnumerable<Effect.ReadDirectory> reads)
    {
        var paths = new List<string?>();
        foreach (var read in reads)
        {
            paths.Add(read.Location.FilesystemPath);
        }

        return paths;
    }
}
