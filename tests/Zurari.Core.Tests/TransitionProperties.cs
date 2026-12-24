using System.Collections.Immutable;
using CsCheck;
using Zurari.Core;
using static Zurari.TestSupport.TestPanes;

namespace Zurari.Core.Tests;

/// <summary>
/// Property-based tests (rwf's proptest equivalent). As Msg variants are added,
/// extend <see cref="GenMsg"/> so every property automatically covers them.
/// </summary>
public class TransitionProperties
{
    private static Gen<int> GenColumnIndex => Gen.Int[-2, 4];

    /// <summary>
    /// Ids a generated message may address. ToggleSplit and NewTab hand out NextPaneId, and a tab
    /// switch brings other panes on screen, so the live panes can be any small id - and the others
    /// parked or closed ones, which must ignore what is sent to them. 4000 is never reached and
    /// exercises the unknown-pane path. Pane 0 is weighted up so chains of messages to the one pane
    /// that always exists at the start stay common.
    /// </summary>
    private static Gen<PaneId> GenPaneId => Gen.FrequencyConst(
        (5, new PaneId(0)),
        (2, new PaneId(1)),
        (2, new PaneId(2)),
        (1, new PaneId(3)),
        (1, new PaneId(4)),
        (1, new PaneId(5)),
        (1, new PaneId(6)),
        (1, new PaneId(4000)));

    /// <summary>Tab ids are handed out from 0 up; 4000 is never reached.</summary>
    private static Gen<TabId> GenTabId => Gen.OneOfConst(
        new TabId(0), new TabId(1), new TabId(2), new TabId(3), new TabId(4), new TabId(4000));

    private static Gen<ColumnRef> GenColumnRef =>
        Gen.Select(GenPaneId, GenColumnIndex).Select(t => new ColumnRef(t.Item1, t.Item2));

    private static Gen<int> GenEntryIndex => Gen.Int[-2, 4];

    private static Gen<int> GenPageSize => Gen.Int[-3, 8];

    private static Gen<string> GenPath => Gen.OneOfConst(
        "",
        @"C:\",
        @"D:\",
        @"C:\Users",
        @"C:\Users\someone",
        @"C:\stale");

    private static Gen<ImmutableArray<string>> GenPaths =>
        GenPath.List[0, 3].Select(list => list.ToImmutableArray());

    /// <summary>
    /// Locations a column or a column-keyed result can refer to. Covers both cases of the union -
    /// the drive list has no filesystem path, which is exactly the branch that used to be the
    /// empty-string sentinel - plus enough distinct real directories that staleness checks
    /// (a result arriving for a location the column no longer shows) are actually exercised.
    /// </summary>
    private static Gen<Location> GenLocation => Gen.OneOfConst<Location>(
        Location.Drives.Instance,
        new Location.RealDirectory(@"C:\"),
        new Location.RealDirectory(@"D:\"),
        new Location.RealDirectory(@"C:\Users"),
        new Location.RealDirectory(@"C:\Users\someone"),
        new Location.RealDirectory(@"C:\stale"));

    private static Gen<bool> GenIsMove => Gen.OneOfConst(true, false);

    private static Gen<int> GenJobId => Gen.Int[-2, 4];

    private static Gen<ConflictDecision> GenConflictDecision => Gen.OneOfConst(
        ConflictDecision.Overwrite, ConflictDecision.OverwriteIfNewer, ConflictDecision.Skip,
        ConflictDecision.Rename, ConflictDecision.Cancel);

    private static Gen<PreviewKind> GenPreviewKind => Gen.OneOfConst(
        PreviewKind.None, PreviewKind.Loading, PreviewKind.Image, PreviewKind.Text, PreviewKind.Binary);

    private static Gen<ImmutableArray<byte>> GenImageBytes => Gen.OneOfConst(
        ImmutableArray<byte>.Empty, ImmutableArray.Create<byte>(1, 2, 3));

    private static Gen<PreviewMetadata?> GenPreviewMetadata => Gen.OneOfConst<PreviewMetadata?>(
        null,
        new PreviewMetadata("file.txt", 1024, new DateTime(2024, 1, 1), new DateTime(2024, 1, 2)),
        new PreviewMetadata(
            "pic.png", 2048, new DateTime(2024, 1, 1), new DateTime(2024, 1, 2), PixelWidth: 100, PixelHeight: 50, BitsPerPixel: 24));

    private static Gen<EntryKind> GenEntryKind => Gen.OneOfConst(
        EntryKind.Drive,
        EntryKind.Directory,
        EntryKind.File,
        EntryKind.Header);

    /// <summary>
    /// Entries carry a group so that collapsing one actually narrows the view - a generated header
    /// with no group would toggle nothing, and the subsequence invariant would never be tested
    /// against a list that is genuinely shorter than the one it came from.
    /// </summary>
    private static Gen<Entry> GenEntry =>
        Gen.Select(
                Gen.OneOfConst("a", "b", "c"),
                GenEntryKind,
                Gen.OneOfConst("g1", "g2"),
                Gen.OneOfConst<string?>(null, @"D:\somewhere"))
            .Select(t => new Entry(t.Item1, t.Item2, Group: t.Item3, OriginalPath: t.Item4));

    private static Gen<ImmutableArray<Entry>> GenEntries =>
        GenEntry.List[0, 3].Select(list => list.ToImmutableArray());

    private static AppState Start(bool split) =>
        split ? Transition.Apply(AppState.Initial, new Msg.ToggleSplit()).State : AppState.Initial;

    private static Gen<Msg> GenMsg => Gen.Frequency((10, GenOtherMsg), (1, GenTabMsg));

    /// <summary>Window-level tabs. NewTab twice: the rest do nothing until there is a second tab.</summary>
    private static Gen<Msg> GenTabMsg => Gen.OneOf(
        Gen.Const<Msg>(new Msg.NewTab()),
        Gen.Const<Msg>(new Msg.NewTab()),
        Gen.Const<Msg>(new Msg.CloseTab()),
        GenTabId.Select(id => (Msg)new Msg.CloseTab(id)),
        GenTabId.Select(id => (Msg)new Msg.ActivateTab(id)),
        Gen.OneOfConst(1, -1, 0, 3, int.MinValue).Select(d => (Msg)new Msg.CycleTab(d)),
        Gen.Int[-2, 4].Select(i => (Msg)new Msg.ActivateTabAt(i)),
        Gen.Select(GenTabId, Gen.Int[-1, 4]).Select(t => (Msg)new Msg.MoveTab(t.Item1, t.Item2)),
        Gen.Const<Msg>(new Msg.ToggleTabBar()),
        Gen.Const<Msg>(new Msg.OpenPicker(PickerKind.Tabs)),
        Gen.Const<Msg>(new Msg.PickerCloseTab()),
        GenSession.Select(s => (Msg)new Msg.RestoreSession(s)));

    /// <summary>Saved sessions, damaged ones too: no tabs, no panes, too many of either, indices out of range.</summary>
    private static Gen<SessionSnapshot> GenSession
    {
        get
        {
            var pane = Gen.Select(
                    Gen.OneOfConst<string?>(null, "", @"C:\", @"C:\Users", "nonsense"),
                    Gen.OneOfConst<string?>(null, "a"),
                    Gen.Bool)
                .Select(t => new SessionPane(t.Item1, t.Item2, ViewOptions.Default with { ShowHidden = t.Item3 }));
            var index = Gen.OneOfConst(int.MinValue, -1, 0, 1, 2, 30);
            var tab = Gen.Select(pane.List[0, 3], index, Gen.Int[0, 9])
                .Select(t => new SessionTab(t.Item3 == 0 ? default : [.. t.Item1], t.Item2));
            return Gen.Select(tab.List[0, 4], index, Gen.Int[0, 19]).Select(t =>
            {
                // Now and then, more tabs than may be open.
                var tabs = new List<SessionTab>(t.Item1);
                while (t.Item3 == 0 && tabs.Count > 0 && tabs.Count <= AppState.MaxTabs)
                {
                    tabs.AddRange(t.Item1);
                }

                return new SessionSnapshot(t.Item3 == 1 ? default : [.. tabs], t.Item2);
            });
        }
    }

    private static Gen<Msg> GenOtherMsg => Gen.OneOf(
        Gen.Const<Msg>(new Msg.Noop()),
        GenColumnRef.Select(r => (Msg)new Msg.CursorUp(r)),
        GenColumnRef.Select(r => (Msg)new Msg.CursorDown(r)),
        Gen.Select(GenColumnRef, GenPageSize).Select(t => (Msg)new Msg.CursorPageUp(t.Item1, t.Item2)),
        Gen.Select(GenColumnRef, GenPageSize).Select(t => (Msg)new Msg.CursorPageDown(t.Item1, t.Item2)),
        GenColumnRef.Select(r => (Msg)new Msg.CursorHome(r)),
        GenColumnRef.Select(r => (Msg)new Msg.CursorEnd(r)),
        Gen.Select(GenColumnRef, GenEntryIndex).Select(t => (Msg)new Msg.CursorTo(t.Item1, t.Item2)),
        GenColumnRef.Select(r => (Msg)new Msg.FocusColumn(r)),
        Gen.Select(Gen.Select(GenColumnRef, GenEntryIndex), GenIsMove, GenIsMove)
            .Select(t => (Msg)new Msg.EnterDirectory(t.Item1.Item1, t.Item1.Item2, t.Item2, t.Item3)),
        GenColumnRef.Select(r => (Msg)new Msg.GoToParent(r)),
        Gen.Const<Msg>(new Msg.Refresh()),
        Gen.Select(GenColumnRef, GenLocation, GenEntries).Select(t => (Msg)new Msg.DirectoryLoaded(t.Item1, t.Item2, t.Item3)),
        Gen.Select(GenColumnRef, GenLocation).Select(t => (Msg)new Msg.DirectoryLoadFailed(t.Item1, t.Item2, "error")),
        Gen.Select(Gen.Select(GenColumnRef, GenEntryIndex), GenIsMove)
            .Select(t => (Msg)new Msg.DeleteEntry(t.Item1.Item1, t.Item1.Item2, t.Item2)),
        Gen.Select(
            Gen.Select(GenColumnRef, GenEntryIndex),
            Gen.Select(GenPaths, GenIsMove, GenIsMove))
            .Select(t => (Msg)new Msg.DropFiles(t.Item1.Item1, t.Item1.Item2, t.Item2.Item1, t.Item2.Item2, t.Item2.Item3)),
        Gen.Select(Gen.Select(GenColumnRef, GenLocation), GenPaths)
            .Select(t => (Msg)new Msg.ShellOpCompleted(t.Item1.Item1, t.Item1.Item2, t.Item2)),
        Gen.Select(GenColumnRef, GenLocation).Select(t => (Msg)new Msg.ShellOpFailed(t.Item1, t.Item2, "error")),
        Gen.Select(GenColumnRef, GenEntryIndex).Select(t => (Msg)new Msg.ToggleMark(t.Item1, t.Item2)),
        GenColumnRef.Select(r => (Msg)new Msg.ToggleMarkAtCursor(r)),
        GenColumnRef.Select(r => (Msg)new Msg.ClearMarks(r)),
        Gen.Select(GenColumnRef, GenIsMove).Select(t => (Msg)new Msg.DeleteMarked(t.Item1, t.Item2)),
        Gen.Select(
            Gen.Select(GenColumnRef, GenEntryIndex),
            Gen.Select(GenEntryIndex, GenIsMove))
            .Select(t => (Msg)new Msg.MarkRange(t.Item1.Item1, t.Item1.Item2, t.Item2.Item1, t.Item2.Item2)),
        Gen.Select(GenColumnRef, GenPaths, GenIsMove)
            .Select(t => (Msg)new Msg.PasteRequested(t.Item1, t.Item2, t.Item3)),
        Gen.Select(GenJobId, Gen.Select(GenColumnIndex, GenColumnIndex))
            .Select(t => (Msg)new Msg.JobProgress(t.Item1, t.Item2.Item1, t.Item2.Item2, t.Item2.Item1, t.Item2.Item2, null)),
        Gen.Select(GenJobId, GenPaths).Select(t => (Msg)new Msg.JobCompleted(t.Item1, 0, t.Item2)),
        GenJobId.Select(i => (Msg)new Msg.JobFailed(i, "error")),
        Gen.Select(GenJobId, GenPaths).Select(t => (Msg)new Msg.JobCancelled(t.Item1, t.Item2)),
        GenJobId.Select(i => (Msg)new Msg.JobCancelRequested(i)),
        GenJobId.Select(i => (Msg)new Msg.JobDismissed(i)),
        Gen.Select(GenPaneId, Gen.Select(GenJobId, GenPreviewKind), Gen.Select(GenImageBytes, GenPreviewMetadata))
            .Select(t => (Msg)new Msg.PreviewLoaded(t.Item1, t.Item2.Item1, t.Item2.Item2, "text", t.Item3.Item1, "label", t.Item3.Item2)),
        Gen.Select(GenPaneId, GenJobId).Select(t => (Msg)new Msg.PreviewFailed(t.Item1, t.Item2, "error")),
        Gen.Select(GenPaneId, GenJobId)
            .Select(t => (Msg)new Msg.PreviewLoaded(t.Item1, t.Item2, PreviewKind.Binary, null, [], "timed out", null, TimedOut: true)),
        GenPaneId.Select(p => (Msg)new Msg.RetryPreview(p)),
        GenPaths.Select(paths => (Msg)new Msg.SetCutPending(paths)),
        Gen.Select(GenJobId, Gen.Int[1, 3], Gen.Bool).Select(t => (Msg)new Msg.JobConflictAsked(
            t.Item1,
            new ConflictItem(
                t.Item2, 3, "a.txt", @"C:\a.txt", default, 1, @"D:\a.txt", default, 2,
                RenameError: t.Item3 ? "refused" : null, AttemptedName: t.Item3 ? "b.txt" : null))),
        Gen.Select(GenJobId, GenConflictDecision, Gen.Bool)
            .Select(t => (Msg)new Msg.JobConflictResolved(t.Item1, t.Item2, t.Item3, t.Item2 == ConflictDecision.Rename ? "b.txt" : null)),
        Gen.Const<Msg>(new Msg.ConflictRenameBegin()),
        Gen.OneOfConst("", "b.txt").Select(text => (Msg)new Msg.ConflictRenameTextChanged(text)),
        Gen.Bool.Select(submit => (Msg)new Msg.ConflictRenameEnd(submit)),
        Gen.Const<Msg>(new Msg.ToggleTaskPanel()),
        Gen.Const<Msg>(new Msg.TogglePreview()),
        GenPath.Select(p => (Msg)new Msg.ExternalDirectoryChanged(p)),
        GenColumnRef.Select(r => (Msg)new Msg.PinFocusedLocation(r)),
        GenColumnRef.Select(r => (Msg)new Msg.PinEntryAtCursor(r)),
        Gen.Select(GenColumnRef, GenEntryIndex).Select(t => (Msg)new Msg.ToggleSection(t.Item1, t.Item2)),
        Gen.Select(GenColumnRef, Gen.OneOfConst("g1", "g2").List[0, 2])
            .Select(t => (Msg)new Msg.CollapsedGroupsRestored(t.Item1, [.. t.Item2])),
        Gen.OneOfConst(@"E:\", @"Z:\").Select(d => (Msg)new Msg.ImageMounted(d)),
        Gen.OneOfConst("ok", "failed").Select(m => (Msg)new Msg.NoticeRaised(m)),
        Gen.Const<Msg>(new Msg.DismissNotice()),
        Gen.OneOfConst(SortMode.Name, SortMode.Extension, SortMode.Size, SortMode.Modified)
            .Select(m => (Msg)new Msg.SetSortMode(m)),
        Gen.Const<Msg>(new Msg.ToggleDirectoriesFirst()),
        Gen.Const<Msg>(new Msg.ToggleHiddenFiles()),
        Gen.Const<Msg>(new Msg.EnterSortMode()),
        Gen.Const<Msg>(new Msg.ExitSortMode()),
        Gen.OneOfConst(SortMode.Name, SortMode.Extension, SortMode.Size, SortMode.Modified)
            .Select(m => (Msg)new Msg.SetSortDescending(m)),
        GenColumnRef.Select(r => (Msg)new Msg.CreateFolderRequested(r)),
        GenColumnRef.Select(r => (Msg)new Msg.CreateFolderAtCursor(r)),
        GenColumnRef.Select(r => (Msg)new Msg.RenameRequested(r)),
        Gen.Const<Msg>(new Msg.RenameCancelled()),
        Gen.OneOfConst("a", "", "bad:name").Select(n => (Msg)new Msg.RenameSubmitted(n)),
        Gen.Select(GenColumnRef, GenLocation, Gen.OneOfConst("a", "b"))
            .Select(t => (Msg)new Msg.RenameCompleted(t.Item1, t.Item2, t.Item3, "renamed")),
        Gen.Select(GenColumnRef, GenLocation, Gen.OneOfConst("a", "b"))
            .Select(t => (Msg)new Msg.RenameFailed(t.Item1, t.Item2, t.Item3, "nope")),
        Gen.Select(GenColumnRef, GenLocation).Select(t => (Msg)new Msg.FolderCreated(t.Item1, t.Item2, "new")),
        Gen.Select(
                GenPaneId,
                Gen.OneOfConst(SortMode.Name, SortMode.Size),
                Gen.OneOfConst(true, false),
                Gen.OneOfConst(true, false))
            .Select(t => (Msg)new Msg.ViewRestored(t.Item1, new ViewOptions(new SortOrder(t.Item2, t.Item3, t.Item4)))),
        Gen.Select(GenPaneId, GenJobId).Select(t => (Msg)new Msg.PreviewCapacityLoaded(
            t.Item1, t.Item2, new PreviewCapacity("vol", "kind", UsedBytes: 1, TotalBytes: 2))),
        Gen.Const<Msg>(new Msg.PlacesChanged()),
        Gen.Const<Msg>(new Msg.ToggleSplit()),
        GenPaneId.Select(p => (Msg)new Msg.FocusPane(p)),
        Gen.Const<Msg>(new Msg.SwapPanes()),
        Gen.Const<Msg>(new Msg.SyncToOtherPane()),
        GenIsMove.Select(m => (Msg)new Msg.CopyToOtherPane(m)),
        Gen.Const<Msg>(new Msg.SendToWindow()),
        Gen.Const<Msg>(new Msg.BeginSearch()),
        GenQueryText.Select(t => (Msg)new Msg.SearchTextChanged(t)),
        Gen.OneOfConst(1, -1, 0, 3).Select(d => (Msg)new Msg.SearchStep(d)),
        Gen.Const<Msg>(new Msg.ToggleSearchRegex()),
        GenIsMove.Select(r => (Msg)new Msg.EndSearch(r)),
        Gen.Const<Msg>(new Msg.BeginLeap()),
        GenQueryText.Select(t => (Msg)new Msg.LeapTextChanged(t)),
        Gen.Const<Msg>(new Msg.LeapStepIn()),
        Gen.Const<Msg>(new Msg.LeapStepOut()),
        Gen.Const<Msg>(new Msg.LeapToRoot()),
        GenIsMove.Select(r => (Msg)new Msg.EndLeap(r)),
        Gen.Select(Gen.OneOfConst("a", "b", "ab", "x"), Gen.OneOfConst<System.Text.RegularExpressions.Regex?>(null, MigemoA, MigemoB))
            .Select(t => (Msg)new Msg.MigemoExpanded(t.Item1, t.Item2)),
        Gen.OneOfConst(PickerKind.Bookmarks, PickerKind.History, PickerKind.Destination, PickerKind.Tabs).Select(k => (Msg)new Msg.OpenPicker(k)),
        GenQueryText.Select(t => (Msg)new Msg.PickerTextChanged(t)),
        Gen.OneOfConst(1, -1, 0, 5).Select(d => (Msg)new Msg.PickerStep(d)),
        Gen.Int[-1, 3].Select(i => (Msg)new Msg.PickerSelect(i)),
        Gen.Const<Msg>(new Msg.PickerConfirm()),
        Gen.Const<Msg>(new Msg.PickerCancel()),
        Gen.Const<Msg>(new Msg.PickerCloseTab()),
        Gen.Const<Msg>(new Msg.BeginAddress()),
        GenPaneId.Select(p => (Msg)new Msg.BeginPathEdit(p)),
        Gen.OneOfConst("", @"C:\a", "rel", "  ").Select(t => (Msg)new Msg.AddressTextChanged(t)),
        GenIsMove.Select(b => (Msg)new Msg.EndAddress(b)),
        Gen.Select(
                GenPaneId,
                Gen.OneOfConst(@"C:\", @"C:\a", @"C:\a\b", @"\\srv\share\x", "", "relative"),
                Gen.OneOfConst<string?>(null, "a", "x.txt"),
                GenIsMove)
            .Select(t => (Msg)new Msg.JumpResolved(t.Item1, t.Item2, t.Item3, t.Item4)),
        Gen.Select(GenPaneId, Gen.OneOf(Gen.Const(@"C:\a"), GenPath))
            .Select(t => (Msg)new Msg.JumpFailed(t.Item1, t.Item2, "not found")),
        Gen.Select(
                Gen.OneOfConst(OperationKind.Copy, OperationKind.Move, OperationKind.Delete, OperationKind.Rename),
                GenRecord.Array[0, 3])
            .Select(t => (Msg)new Msg.OperationFinished(t.Item1, new DateTime(2026, 12, 5, 14, 32, 0), [.. t.Item2])),
        Gen.Const<Msg>(new Msg.OpenReports()),
        Gen.OneOfConst(1, -1, 0, 5).Select(d => (Msg)new Msg.ReportStep(d)),
        Gen.OneOfConst(1, -1, 3).Select(d => (Msg)new Msg.ReportSwitch(d)),
        Gen.Int[-1, 3].Select(i => (Msg)new Msg.ReportSelect(i)),
        Gen.Const<Msg>(new Msg.ReportConfirm()),
        Gen.OneOfConst(1, -1, 10).Select(d => (Msg)new Msg.ReportMove(d)),
        Gen.Bool.Select(b => (Msg)new Msg.ReportFocus(b)),
        Gen.Select(GenRecord, Gen.Int[1, 3], Gen.Int[-1, 3], Gen.Bool)
            .Select(t => (Msg)new Msg.OperationFinished(
                OperationKind.Move,
                new DateTime(2026, 12, 5, 14, 33, 0),
                [t.Item1],
                new ReversalPlan(
                    99, t.Item2, OperationKind.Move, t.Item4, default,
                    [new ReversalItem(t.Item3, new Reversal.MoveBack(@"C:\b\x.txt", @"C:\a\x.txt"), t.Item1)]))),
        Gen.Const<Msg>(new Msg.ReportToggleTick()),
        Gen.Const<Msg>(new Msg.ReportTickAll()),
        Gen.Const<Msg>(new Msg.ReportUndo()),
        Gen.Select(Gen.Int[1, 4], Gen.Int[-1, 2].Array[0, 2])
            .Select(t => (Msg)new Msg.ReversalsChecked(t.Item1, [.. Array.ConvertAll(t.Item2, row => new ReversalBlock(row, "gone"))])),
        Gen.Bool.Select(b => (Msg)new Msg.ReversalAnswered(b)),
        Gen.Const<Msg>(new Msg.CloseReports()));

    private static Gen<OperationRecord> GenRecord => Gen.Select(
            Gen.OneOfConst<string?>(@"C:\a\x.txt", null),
            Gen.OneOfConst<string?>(@"C:\b\x.txt", null),
            Gen.OneOfConst(OperationOutcome.Ok, OperationOutcome.Skipped, OperationOutcome.Failed),
            Gen.Bool)
        .Select(t => new OperationRecord(t.Item1, t.Item2, t.Item3, Overwrote: t.Item4));

    private static readonly System.Text.RegularExpressions.Regex MigemoA = new("[ac]", NameQuery.PatternOptions);

    private static readonly System.Text.RegularExpressions.Regex MigemoB = new("b|c", NameQuery.PatternOptions);

    /// <summary>Texts for search and Leap: names the generated entries have, AND segments, and a bad regex.</summary>
    private static Gen<string> GenQueryText => Gen.OneOfConst("", "a", "b", "ab", "a b", "x", "(", "c");

    [Fact]
    public void Any_msg_sequence_yields_valid_state_and_effects()
    {
        Gen.Select(Gen.Bool, GenMsg.List[0, 50]).Sample(t => AssertStaysValid(Start(t.Item1), t.Item2));
    }

    /// <summary>
    /// The same with half the messages about tabs, so several tabs - split ones, closed ones - are the
    /// common case rather than the rare one. Half the runs start owing a jump per pane, which only a
    /// restored tab does: ToggleSplit, SwapPanes and the tab switches must keep those in step.
    /// </summary>
    [Fact]
    public void Tab_heavy_msg_sequences_yield_valid_states()
    {
        Gen.Select(Gen.Bool, Gen.Bool, Gen.Frequency((1, GenOtherMsg), (1, GenTabMsg)).List[0, 60]).Sample(t =>
        {
            var state = Start(t.Item1);
            if (t.Item2)
            {
                var jumps = new PendingJump?[state.Panes.Length];
                jumps[0] = new PendingJump(@"C:\a", "x.txt");
                state = state with { LiveJumps = [.. jumps] };
            }

            AssertStaysValid(state, t.Item3);
        });
    }

    private static void AssertStaysValid(AppState state, List<Msg> msgs)
    {
        foreach (var msg in msgs)
        {
            var (next, effects) = Transition.Apply(state, msg);
            Assert.NotNull(next);
            Assert.NotNull(effects);
            Assert.Empty(next.CheckInvariants());
            // Preview.Generation only ever increases - PreviewLoaded/PreviewFailed never bump
            // it themselves, and ReconcilePreview only bumps forward. Parking a tab and coming
            // back to it must not restart it either; a closed tab's panes start over.
            var earlier = OpenPanes(state);
            foreach (var pane in OpenPanes(next))
            {
                if (earlier.Find(p => p.Id == pane.Id) is { } before)
                {
                    Assert.True(pane.Preview.Generation >= before.Preview.Generation);
                }
            }

            if (next.ActiveTab != state.ActiveTab && msg is not Msg.NewTab)
            {
                AssertArrivalReadsEverything(next, effects);
            }

            state = next;
        }
    }

    /// <summary>
    /// A tab that has just come on screen: every column is loading and asked for once, and every owed
    /// jump is asked. Matched by location as well as ref, because a parked cursor can have been moved
    /// (a section collapsed from another tab), and then the child column is replaced after the old
    /// one's read was already listed.
    /// </summary>
    private static void AssertArrivalReadsEverything(AppState state, IReadOnlyList<Effect> effects)
    {
        var reads = TestEffects.Of<Effect.ReadDirectory>(effects);
        var jumps = TestEffects.Of<Effect.ResolveJump>(effects);
        for (var p = 0; p < state.Panes.Length; p++)
        {
            var pane = state.Panes[p];
            for (var i = 0; i < pane.Columns.Length; i++)
            {
                var at = pane.Ref(i);
                var location = pane.Columns[i].Location;
                Assert.Equal(LoadState.Loading, pane.Columns[i].Load);
                Assert.Single(reads, r => r.At == at && r.Location == location);
            }

            var owed = state.LiveJumps.IsEmpty ? null : state.LiveJumps[p];
            Assert.Equal(owed is null ? 0 : 1, jumps.FindAll(j => j.Pane == pane.Id).Count);
        }
    }

    [Fact]
    public void Only_view_changing_msgs_emit_SetPaneViews()
    {
        Gen.Select(Gen.Bool, GenMsg.List[0, 50]).Sample(t =>
        {
            var state = Start(t.Item1);
            foreach (var msg in t.Item2)
            {
                var (next, effects) = Transition.Apply(state, msg);
                var mayPersistViews = msg is Msg.SetSortMode or Msg.SetSortDescending
                    or Msg.ToggleDirectoriesFirst or Msg.ToggleHiddenFiles
                    or Msg.ToggleSplit or Msg.SwapPanes;
                if (!mayPersistViews)
                {
                    Assert.Empty(TestEffects.Of<Effect.SetPaneViews>(effects));
                }

                state = next;
            }
        });
    }

    [Fact]
    public void Apply_is_deterministic()
    {
        // A prefix first, so jobs, cursor memory, collapsed sections and two panes are present for
        // the comparator to look at; from Initial alone most of it is never exercised.
        // Half the runs start from an open split: ToggleSplit is one of ~60 alternatives, so left to
        // chance most cases never have two panes.
        Gen.Select(Gen.Bool, GenMsg.List[0, 20], GenMsg).Sample(t =>
        {
            var s = Start(t.Item1);
            foreach (var prefixMsg in t.Item2)
            {
                s = Transition.Apply(s, prefixMsg).State;
            }

            var first = Transition.Apply(s, t.Item3);
            var second = Transition.Apply(s, t.Item3);

            AssertStatesEqual(first.State, second.State);
            AssertEffectsEqual(first.Effects, second.Effects);
        });
    }

    private static List<Pane> OpenPanes(AppState state)
    {
        var panes = new List<Pane>(state.Panes);
        foreach (var tab in state.OtherTabs)
        {
            panes.AddRange(tab.Panes);
        }

        return panes;
    }

    /// <summary>
    /// A message addressed to a pane that was open and has been closed - or is in a parked tab -
    /// changes nothing: same instance, no effects. Restricted to pane-addressed messages on purpose - those that fan out
    /// to every pane (Refresh, ExternalDirectoryChanged, job results, ShellOpCompleted) legitimately
    /// change state whatever pane id they carry.
    /// </summary>
    [Fact]
    public void A_message_for_a_closed_pane_changes_nothing()
    {
        Gen.Select(Gen.Bool, GenMsg.List[0, 20], Gen.Int[-2, 4], GenLocation, GenEntries).Sample(t =>
        {
            var s = Start(t.Item1);
            foreach (var prefixMsg in t.Item2)
            {
                s = Transition.Apply(s, prefixMsg).State;
            }

            // Every id that has been handed out and is not on screen.
            for (var id = 0; id < s.NextPaneId; id++)
            {
                var closed = new PaneId(id);
                if (s.IndexOfPane(closed) >= 0)
                {
                    continue;
                }

                var at = new ColumnRef(closed, 0);
                var n = t.Item3;
                var late = new Msg[]
                {
                    new Msg.CursorUp(at),
                    new Msg.CursorDown(at),
                    new Msg.CursorTo(at, n),
                    new Msg.EnterDirectory(at, n, FocusChild: n % 2 == 0),
                    new Msg.PreviewLoaded(closed, n, PreviewKind.Text, "text", [], "label", null),
                    new Msg.PreviewFailed(closed, n, "error"),
                    new Msg.RetryPreview(closed),
                    new Msg.DirectoryLoaded(at, t.Item4, t.Item5),
                    new Msg.DirectoryLoadFailed(at, t.Item4, "error"),
                    new Msg.PreviewCapacityLoaded(closed, n, new PreviewCapacity("vol", "kind", UsedBytes: 1, TotalBytes: 2)),
                    new Msg.ShellOpFailed(at, t.Item4, "error"),
                    new Msg.ViewRestored(closed, ViewOptions.Default),
                    new Msg.JumpResolved(closed, @"C:\a", null),
                    new Msg.JumpFailed(closed, @"C:\a", "not found"),
                };
                foreach (var msg in late)
                {
                    var (next, effects) = Transition.Apply(s, msg);

                    Assert.Same(s, next);
                    Assert.Empty(effects);
                }
            }
        });
    }

    // Record equality compares ImmutableArray members by reference. Two runs from one state share the
    // generated message's arrays but build new ones inside Core, so effects carrying an array are
    // compared with the array blanked and then element by element.
    private static void AssertEffectsEqual(IReadOnlyList<Effect> expected, IReadOnlyList<Effect> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            // When the determinism test fails on a new effect that carries an array, add a case here.
            switch (expected[i])
            {
                case Effect.DeleteToRecycleBin e:
                    var d = Assert.IsType<Effect.DeleteToRecycleBin>(actual[i]);
                    Assert.Equal(e with { Targets = default }, d with { Targets = default });
                    Assert.Equal(e.Targets, d.Targets);
                    break;
                case Effect.ShellCopyOrMove e:
                    var c = Assert.IsType<Effect.ShellCopyOrMove>(actual[i]);
                    Assert.Equal(e with { Paths = default }, c with { Paths = default });
                    Assert.Equal(e.Paths, c.Paths);
                    break;
                case Effect.RunFileJob e:
                    var r = Assert.IsType<Effect.RunFileJob>(actual[i]);
                    Assert.Equal(e with { Sources = default }, r with { Sources = default });
                    Assert.Equal(e.Sources, r.Sources);
                    break;
                case Effect.CheckReversals e:
                    AssertPlansEqual(e.Plan, Assert.IsType<Effect.CheckReversals>(actual[i]).Plan);
                    break;
                case Effect.RunReversals e:
                    AssertPlansEqual(e.Plan, Assert.IsType<Effect.RunReversals>(actual[i]).Plan);
                    break;
                case Effect.SetCollapsedGroups e:
                    var g = Assert.IsType<Effect.SetCollapsedGroups>(actual[i]);
                    Assert.Equal(e with { Groups = default }, g with { Groups = default });
                    Assert.Equal(e.Groups, g.Groups);
                    break;
                case Effect.SetPaneViews e:
                    var v = Assert.IsType<Effect.SetPaneViews>(actual[i]);
                    Assert.Equal(e with { TopFirst = default }, v with { TopFirst = default });
                    Assert.Equal(e.TopFirst, v.TopFirst);
                    break;
                default:
                    Assert.Equal(expected[i], actual[i]);
                    break;
            }
        }
    }

    private static void AssertPlansEqual(ReversalPlan? expected, ReversalPlan? actual)
    {
        Assert.Equal(expected is null, actual is null);
        if (expected is not null && actual is not null)
        {
            Assert.Equal(expected with { Items = default }, actual with { Items = default });
            Assert.Equal(expected.Items, actual.Items);
        }
    }

    // ImmutableArray<T> and ImmutableHashSet<T> compare by reference under record equality, so two
    // independently built states with equal content would compare unequal. Every such member is
    // blanked on a copy, which leaves record equality to cover every scalar member - a field added
    // later is compared without anyone remembering to list it - and the blanked members are then
    // compared element by element. ImmutableArray<T> goes through Assert.Equal's IEnumerable path.
    private static void AssertStatesEqual(AppState expected, AppState actual)
    {
        Assert.Equal(
            expected with { Panes = default, OtherTabs = default, ClosedTabs = default, LiveJumps = default, Jobs = default, CursorMemory = default, CutPending = default, History = default, Picker = null, Reports = default, ReportView = null },
            actual with { Panes = default, OtherTabs = default, ClosedTabs = default, LiveJumps = default, Jobs = default, CursorMemory = default, CutPending = default, History = default, Picker = null, Reports = default, ReportView = null });
        Assert.Equal(expected.LiveJumps, actual.LiveJumps);
        AssertWorkspacesEqual(expected.OtherTabs, actual.OtherTabs);
        AssertWorkspacesEqual(expected.ClosedTabs, actual.ClosedTabs);
        Assert.Equal(expected.History, actual.History);
        Assert.Equal(expected.Reports.Length, actual.Reports.Length);
        for (var r = 0; r < expected.Reports.Length; r++)
        {
            Assert.Equal(expected.Reports[r] with { Records = default }, actual.Reports[r] with { Records = default });
            Assert.Equal(expected.Reports[r].Records, actual.Reports[r].Records);
        }

        Assert.Equal(expected.ReportView is null, actual.ReportView is null);
        if (expected.ReportView is { } ev && actual.ReportView is { } av)
        {
            Assert.Equal(ev with { Ticked = [], Check = null }, av with { Ticked = [], Check = null });
            Assert.Equal(ev.Ticked, av.Ticked);
            AssertPlansEqual(ev.Check?.Plan, av.Check?.Plan);
            Assert.Equal(ev.Check?.Blocked, av.Check?.Blocked);
        }

        Assert.Equal(expected.Picker is null, actual.Picker is null);
        if (expected.Picker is { } ep && actual.Picker is { } ap)
        {
            Assert.Equal(ep.Kind, ap.Kind);
            Assert.Equal(ep.Pane, ap.Pane);
            Assert.Equal(ep.Items, ap.Items);
            Assert.Equal(ep.Visible, ap.Visible);
            Assert.Equal(ep.Cursor, ap.Cursor);
            AssertQueriesEqual(ep.Query, ap.Query);
            Assert.Equal(ep.Transfer?.Sources, ap.Transfer?.Sources);
        }
        Assert.Equal(expected.Jobs.Length, actual.Jobs.Length);
        for (var j = 0; j < expected.Jobs.Length; j++)
        {
            var ej = expected.Jobs[j];
            var aj = actual.Jobs[j];
            AssertPlansEqual(ej.Reversal, aj.Reversal);
            Assert.Equal(ej with { Sources = default, Reversal = null }, aj with { Sources = default, Reversal = null });
            Assert.Equal(ej.Sources, aj.Sources);
        }

        Assert.Equal(expected.CursorMemory, actual.CursorMemory);
        Assert.Equal(expected.CutPending, actual.CutPending);
        AssertPanesEqual(expected.Panes, actual.Panes);
    }

    private static void AssertWorkspacesEqual(ImmutableArray<Workspace> expected, ImmutableArray<Workspace> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var t = 0; t < expected.Length; t++)
        {
            Assert.Equal(expected[t].Id, actual[t].Id);
            Assert.Equal(expected[t].FocusedPane, actual[t].FocusedPane);
            Assert.Equal(expected[t].PendingJumps, actual[t].PendingJumps);
            AssertPanesEqual(expected[t].Panes, actual[t].Panes);
        }
    }

    private static void AssertPanesEqual(ImmutableArray<Pane> expected, ImmutableArray<Pane> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var p = 0; p < expected.Length; p++)
        {
            var e = expected[p];
            var a = actual[p];
            Assert.Equal(
                e with { Columns = default, Preview = PreviewState.Initial, Search = null, Leap = null },
                a with { Columns = default, Preview = PreviewState.Initial, Search = null, Leap = null });
            AssertSearchesEqual(e.Search, a.Search);
            AssertLeapsEqual(e.Leap, a.Leap);
            Assert.Equal(e.Preview with { ImageBytes = default }, a.Preview with { ImageBytes = default });
            Assert.Equal(e.Preview.ImageBytes, a.Preview.ImageBytes);
            Assert.Equal(e.Columns.Length, a.Columns.Length);
            for (var c = 0; c < e.Columns.Length; c++)
            {
                var ec = e.Columns[c];
                var ac = a.Columns[c];
                // Empty rather than default: an ImmutableHashSet is a reference type, so default is null.
                Assert.Equal(
                    ec with { Entries = default, AllEntries = default, CollapsedGroups = ImmutableHashSet<string>.Empty, Filter = null },
                    ac with { Entries = default, AllEntries = default, CollapsedGroups = ImmutableHashSet<string>.Empty, Filter = null });
                AssertQueriesEqual(ec.Filter, ac.Filter);
                Assert.Equal(ec.Entries, ac.Entries);
                Assert.Equal(ec.AllEntries, ac.AllEntries);
                Assert.True(ec.CollapsedGroups.SetEquals(ac.CollapsedGroups));
            }
        }
    }

    // NameQuery, SearchState and LeapState hold immutable collections, which compare by reference;
    // two runs of the same message build equal ones, not the same ones.
    private static void AssertQueriesEqual(NameQuery? expected, NameQuery? actual)
    {
        if (expected is null || actual is null)
        {
            Assert.Equal(expected is null, actual is null);
            return;
        }

        Assert.Equal(expected.Text, actual.Text);
        Assert.Equal(expected.IsRegex, actual.IsRegex);
        Assert.Equal(expected.Patterns.Count, actual.Patterns.Count);
        foreach (var (word, pattern) in expected.Patterns)
        {
            Assert.Same(pattern, actual.Patterns[word]);
        }

        Assert.True(expected.Pending.SetEquals(actual.Pending));
    }

    private static void AssertSearchesEqual(SearchState? expected, SearchState? actual)
    {
        if (expected is null || actual is null)
        {
            Assert.Equal(expected is null, actual is null);
            return;
        }

        Assert.Equal(expected.ColumnIndex, actual.ColumnIndex);
        Assert.Equal(expected.AnchorName, actual.AnchorName);
        Assert.Equal(expected.Matches, actual.Matches);
        Assert.Equal(expected.MatchIndex, actual.MatchIndex);
        Assert.Equal(expected.MatchedEntries, actual.MatchedEntries);
        AssertQueriesEqual(expected.Query, actual.Query);
    }

    private static void AssertLeapsEqual(LeapState? expected, LeapState? actual)
    {
        if (expected is null || actual is null)
        {
            Assert.Equal(expected is null, actual is null);
            return;
        }

        Assert.Equal(expected.RootIndex, actual.RootIndex);
        Assert.Equal(expected.RootCursorName, actual.RootCursorName);
        Assert.Equal(expected.AutoEnterArmed, actual.AutoEnterArmed);
        Assert.Equal(expected.Trail.Length, actual.Trail.Length);
        for (var i = 0; i < expected.Trail.Length; i++)
        {
            AssertQueriesEqual(expected.Trail[i], actual.Trail[i]);
        }
    }
}
