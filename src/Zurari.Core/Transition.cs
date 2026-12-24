using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>
/// The single entry point for state changes. Pure: no I/O, no threads, no
/// clocks — given the same state and message it always returns the same result.
/// </summary>
public static partial class Transition
{
    private static readonly Effect[] NoEffects = [];

    public static (AppState State, IReadOnlyList<Effect> Effects) Apply(AppState state, Msg msg)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(msg);

        var (applied, effects) = ApplyCore(state, msg);
        (applied, effects) = ReconcileModes(applied, effects);
        // Arriving at a tab moves no cursor: what its panes show may be older than what another tab
        // has recorded since.
        if (applied.ActiveTab == state.ActiveTab)
        {
            applied = RememberFocusedCursor(state, applied);
        }

        var remembered = RecordFocusedVisit(state, DropOrphanedOverlays(applied));
        var result = (State: remembered, Effects: effects);
        foreach (var pane in remembered.Panes)
        {
            // Per pane, compared against the same pane before the message. A pane that did not
            // exist before (just opened) compares against nothing, so its child column and preview
            // are set up by the same code that keeps them current.
            var before = state.PaneOf(pane.Id);
            if (ReferenceEquals(before, pane) && state.PreviewHidden == remembered.PreviewHidden)
            {
                // Nothing touched this pane, so there is nothing to reconcile. This is valid only
                // because ReconcileChildColumn and ReconcilePreview read nothing but `before`, the
                // pane itself and PreviewHidden (checked above), and return early when those agree. If either starts reading shared
                // state (CursorMemory, RevealTarget, Notice, ...), remove this skip.
                continue;
            }

            result = ReconcileChildColumn(before, pane.Id, result.State, result.Effects);
            result = ReconcilePreview(before, state.PreviewHidden, pane.Id, result.State, result.Effects);
        }

        return result;
    }

    /// <summary>
    /// Notes where the cursor is in the focused column's location, so coming back here later lands
    /// on the same entry.
    /// </summary>
    /// <remarks>
    /// The focused column only. A column that opened beside the cursor has a cursor nobody chose -
    /// recording that would overwrite where the user actually was the last time they went in.
    /// </remarks>
    private static AppState RememberFocusedCursor(AppState oldState, AppState state)
    {
        if (state.Focused.FocusedColumnOrNull is not { } column)
        {
            return state;
        }

        if (column.CursorName is not { } name)
        {
            return state;
        }

        // Only on an actual move. Recording unconditionally would mean a message that changed
        // nothing still returned a different state, which is the difference between "ignored" and
        // "ignored except for the bookkeeping" - and every test asserting the former would fail.
        var previous = oldState.PaneOf(state.Focused.Id)?.FocusedColumnOrNull;
        if (previous is not null && previous.Location == column.Location && previous.CursorName == name)
        {
            return state;
        }

        return state.RememberCursor(column.Location, name);
    }

    /// <summary>
    /// Keeps the column immediately right of the focused one showing whatever the focused cursor is
    /// pointing at - the Finder/Explorer columns behaviour, where landing on a folder reveals its
    /// contents without entering it. A cursor on anything that is not a container leaves nothing to
    /// its right.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A common post-step of <see cref="Apply"/>, like <see cref="ReconcilePreview"/> and for the
    /// same reason: every message that can move a cursor or change focus has to be followed by it,
    /// and enumerating those in each branch is how one gets missed.
    /// </para>
    /// <para>
    /// <b>Bounded to exactly one column beyond the focus, which is what makes it safe.</b> The child
    /// loads asynchronously, and its <see cref="Msg.DirectoryLoaded"/> runs this again - so if the
    /// rule were "extend wherever a cursor sits on a folder", each load would trigger the next and a
    /// deep chain would unroll itself, forever down a junction that points at its own ancestor.
    /// Reading only the <em>focused</em> column means the grandchild's load extends nothing, because
    /// focus has not moved. Descending stays one keypress per column, exactly as it is today. This is
    /// why the reparse-point visited-set that zurari needs for its own auto-extend is not needed here
    /// (see the plan's deferred list).
    /// </para>
    /// <para>
    /// Does nothing when the column to the right already shows the right place, which is what lets
    /// <see cref="GoToParent"/> keep the chain: moving focus left puts the cursor on the folder the
    /// next column is already showing, so the columns beyond it survive untouched.
    /// </para>
    /// <para>
    /// Reads only <c>before</c> and the pane itself; <see cref="Apply"/> skips it for an untouched
    /// pane on that basis.
    /// </para>
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) ReconcileChildColumn(
        Pane? before, PaneId id, AppState state, IReadOnlyList<Effect> effects)
    {
        if (state.PaneOf(id) is not { } pane)
        {
            return (state, effects);
        }

        if (pane.FocusedColumnOrNull is not { } focusedColumn)
        {
            return (state, effects);
        }

        var focusedIndex = pane.FocusedColumn;
        var wanted = ChildOfCursor(focusedColumn);

        // Nothing the message did changed where the cursor points, so leave the columns alone. This
        // is what keeps a message that was ignored actually ignored, rather than every Apply
        // rebuilding the pane underneath it.
        if (Equals(wanted, ChildOfCursor(before?.FocusedColumnOrNull)))
        {
            return (state, effects);
        }

        var childIndex = focusedIndex + 1;
        var existing = childIndex < pane.Columns.Length ? pane.Columns[childIndex].Location : null;

        if (Equals(wanted, existing))
        {
            return (state, effects);
        }

        var truncated = TakeColumns(pane.Columns, childIndex);
        if (wanted is null)
        {
            return (state.WithPane(pane with { Columns = truncated }), effects);
        }

        var withChild = truncated.Add(new Column(wanted, Entries: [], Cursor: -1, Load: LoadState.Loading));
        return (
            state.WithPane(pane with { Columns = withChild }),
            Append(effects, new Effect.ReadDirectory(pane.Ref(childIndex), wanted, Speculative: true)));
    }

    private static Location? ChildOfCursor(Column? column)
    {
        if (column is null || column.Cursor < 0 || column.Cursor >= column.Entries.Length)
        {
            return null;
        }

        var entry = column.Entries[column.Cursor];
        return entry.Kind is EntryKind.File or EntryKind.Header ? null : ChildLocation(column, entry);
    }

    private static (AppState State, IReadOnlyList<Effect> Effects) ApplyCore(AppState state, Msg msg)
    {
        return msg switch
        {
            Msg.Noop => (state, NoEffects),
            Msg.CursorUp m => (MoveCursor(state, m.At, delta: -1), NoEffects),
            Msg.CursorDown m => (MoveCursor(state, m.At, delta: 1), NoEffects),
            Msg.CursorPageUp m => (MoveCursor(state, m.At, delta: -Math.Max(1, m.PageSize)), NoEffects),
            Msg.CursorPageDown m => (MoveCursor(state, m.At, delta: Math.Max(1, m.PageSize)), NoEffects),
            Msg.CursorHome m => (MoveCursorTo(state, m.At, index: 0), NoEffects),
            Msg.CursorEnd m => (MoveCursorTo(state, m.At, index: int.MaxValue), NoEffects),
            Msg.CursorTo m => (MoveCursorTo(state, m.At, m.EntryIndex), NoEffects),
            Msg.FocusColumn m => (FocusColumn(state, m.At), NoEffects),
            Msg.EnterDirectory m => EnterDirectory(state, m.At, m.EntryIndex, m.FocusChild, m.OpenFile),
            Msg.GoToParent m => (GoToParent(state, m.At), NoEffects),
            Msg.Refresh => Refresh(state),
            Msg.DirectoryLoaded m => (DirectoryLoaded(state, m.At, m.Location, m.Entries), NoEffects),
            Msg.DirectoryLoadFailed m => (DirectoryLoadFailed(state, m.At, m.Location, m.Error), NoEffects),
            Msg.DeleteEntry m => DeleteEntry(state, m.At, m.EntryIndex, m.Permanent),
            Msg.DropFiles m => DropFiles(state, m.At, m.TargetEntryIndex, m.Paths, m.ShiftHeld, m.CtrlHeld),
            Msg.ShellOpCompleted m => ShellOpCompleted(state, m.At, m.ColumnLocation, m.AffectedDirs),
            Msg.ShellOpFailed m => (ShellOpFailed(state, m.At, m.ColumnLocation, m.Error), NoEffects),
            Msg.ToggleMark m => (ToggleMark(state, m.At, m.EntryIndex), NoEffects),
            Msg.ToggleMarkAtCursor m => ToggleMarkAtCursor(state, m.At),
            Msg.ClearMarks m => (ClearMarks(state, m.At), NoEffects),
            Msg.DeleteMarked m => DeleteMarked(state, m.At, m.Permanent),
            Msg.MarkRange m => (MarkRange(state, m.At, m.FromIndex, m.ToIndex, m.Additive), NoEffects),
            Msg.PasteRequested m => PasteRequested(state, m.At, m.Sources, m.IsMove),
            Msg.JobProgress m =>
                (JobProgress(state, m.JobId, m.DoneFiles, m.TotalFiles, m.DoneBytes, m.TotalBytes, m.CurrentFile), NoEffects),
            Msg.JobCompleted m => JobFinished(state, m.JobId, m.AffectedDirs),
            Msg.JobFailed m => (JobFailed(state, m.JobId, m.Error), NoEffects),
            Msg.JobCancelled m => JobFinished(state, m.JobId, m.AffectedDirs),
            Msg.JobCancelRequested m => JobCancelRequested(state, m.JobId),
            Msg.JobDismissed m => (JobDismissed(state, m.JobId), NoEffects),
            Msg.PreviewLoaded m =>
                (PreviewLoaded(state, m.Pane, m.Generation, m.Kind, m.Text, m.ImageBytes, m.BinaryLabel, m.Metadata, m.TimedOut), NoEffects),
            Msg.PreviewFailed m => (PreviewFailed(state, m.Pane, m.Generation, m.Error), NoEffects),
            Msg.PreviewCapacityLoaded m => (PreviewCapacityLoaded(state, m.Pane, m.Generation, m.Capacity), NoEffects),
            Msg.SetCutPending m => (state with { CutPending = m.Paths }, NoEffects),
            Msg.JobConflictAsked m => (JobConflictAsked(state, m.JobId, m.Item), NoEffects),
            Msg.JobConflictResolved m => JobConflictResolved(state, m.JobId, m.Decision, m.ToRest, m.NewName),
            Msg.ConflictRenameBegin => (ConflictRenameBegin(state), NoEffects),
            Msg.ConflictRenameTextChanged m => (state.ConflictRename is { } typing
                ? state with { ConflictRename = typing with { Text = m.Text } } : state, NoEffects),
            Msg.ConflictRenameEnd m => ConflictRenameEnd(state, m.Submit),
            Msg.ToggleTaskPanel => (state with { TaskPanelHidden = !state.TaskPanelHidden }, NoEffects),
            Msg.TogglePreview => (
                state with { PreviewHidden = !state.PreviewHidden }, [new Effect.SetPreviewHidden(!state.PreviewHidden)]),
            Msg.ExternalDirectoryChanged m => ExternalDirectoryChanged(state, m.Path),
            Msg.PinFocusedLocation m => PinFocusedLocation(state, m.At),
            Msg.PinEntryAtCursor m => PinEntryAtCursor(state, m.At),
            Msg.PlacesChanged => ReloadDrivePanes(state),
            Msg.ImageMounted m => ReloadDrivePanes(state with { RevealTarget = new Reveal(m.DriveRoot, null, Location.Drives.Instance) }),
            Msg.NoticeRaised m => (state with { Notice = m.Message }, NoEffects),
            Msg.DismissNotice => (state.Notice is null ? state : state with { Notice = null }, NoEffects),
            Msg.ReportToggleTick => (ReportToggleTick(state), NoEffects),
            Msg.ReportTickAll => (ReportTickAll(state), NoEffects),
            Msg.ReportUndo => ReportUndo(state),
            Msg.ReversalsChecked m => ReversalsChecked(state, m.JobId, m.Blocked),
            Msg.ReversalAnswered m => ReversalAnswered(state, m.Go),
            Msg.OpenPicker m => OpenPicker(state, m.Kind),
            Msg.PickerTextChanged m => PickerTextChanged(state, m.Text),
            Msg.PickerStep m => (PickerStep(state, m.Delta), NoEffects),
            Msg.PickerSelect m => (PickerSelect(state, m.Index), NoEffects),
            Msg.PickerConfirm => PickerConfirm(state),
            Msg.PickerCloseTab => PickerCloseTab(state),
            Msg.PickerCancel => (state.Picker is null ? state : state with { Picker = null }, NoEffects),
            Msg.BeginAddress => (BeginAddress(state), NoEffects),
            Msg.BeginPathEdit m => (BeginPathEdit(state, m.Pane), NoEffects),
            Msg.AddressTextChanged m => (AddressTextChanged(state, m.Text), NoEffects),
            Msg.EndAddress m => EndAddress(state, m.Submit),
            Msg.JumpResolved m => JumpResolved(state, m.Pane, m.Directory, m.RevealName, m.Select),
            Msg.JumpFailed m => (JumpFailed(state, m.Pane, m.Path, m.Error), NoEffects),
            Msg.OperationFinished m => OperationFinished(state, m.Kind, m.FinishedAt, m.Records, m.Plan),
            Msg.OpenReports => (OpenReports(state), NoEffects),
            Msg.ReportStep m => (ReportStep(state, m.Delta), NoEffects),
            Msg.ReportSwitch m => (ReportSwitch(state, m.Delta), NoEffects),
            Msg.ReportSelect m => (ReportSelect(state, m.Index), NoEffects),
            Msg.ReportConfirm => ReportConfirm(state),
            Msg.ReportMove m => (state.ReportView is { OnReports: true }
                ? ReportSwitch(state, m.Delta)
                : ReportStep(state, m.Delta), NoEffects),
            Msg.ReportFocus m => (state.ReportView is { } focusing && focusing.OnReports != m.Reports
                ? state with { ReportView = focusing with { OnReports = m.Reports } }
                : state, NoEffects),
            Msg.CloseReports => (state.ReportView is null ? state : state with { ReportView = null }, NoEffects),
            Msg.RenameRequested m => (BeginRename(state, m.At), NoEffects),
            Msg.RenameCancelled => (state with { Rename = null }, NoEffects),
            Msg.RenameSubmitted m => SubmitRename(state, m.NewName),
            Msg.RenameCompleted m => RenameCompleted(state, m.At, m.Location, m.OldName, m.NewName),
            Msg.RenameFailed m => (RenameFailed(state, m.At, m.Location, m.OldName, m.Error), NoEffects),
            Msg.CreateFolderRequested m => CreateFolder(state, m.At),
            Msg.CreateFolderAtCursor m => CreateFolderAtCursor(state, m.At),
            Msg.FolderCreated m => RereadColumn(state, m.At, m.Location, reveal: m.Name),
            // Each choice sort mode offers also ends it: the mode is one decision long.
            Msg.SetSortMode m => Rederive(
                LeaveSortMode(state), state.Focused.View with { Sort = state.Focused.View.Sort.Select(m.Mode) }),
            Msg.ToggleDirectoriesFirst => Rederive(
                LeaveSortMode(state),
                state.Focused.View with
                {
                    Sort = state.Focused.View.Sort with { DirectoriesFirst = !state.Focused.View.Sort.DirectoriesFirst },
                }),
            Msg.ToggleHiddenFiles => Rederive(
                state, state.Focused.View with { ShowHidden = !state.Focused.View.ShowHidden }),

            // A rename being typed owns the keyboard: a letter meant for the new name must not open a
            // mode whose next keys would re-sort the listing out from under it. Returning the same
            // instance when nothing changes keeps an ignored message from looking like a change.
            Msg.EnterSortMode => (
                state.Rename is not null || state.InputMode == InputMode.Sort
                    ? state
                    : state with { InputMode = InputMode.Sort },
                NoEffects),
            Msg.ExitSortMode => (LeaveSortMode(state), NoEffects),
            Msg.SetSortDescending m => Rederive(
                LeaveSortMode(state),
                state.Focused.View with { Sort = state.Focused.View.Sort with { Mode = m.Mode, Descending = true } }),
            Msg.ViewRestored m => (RestoreView(state, m.Pane, m.View), NoEffects),
            Msg.ToggleSection m => ToggleSection(state, m.At, m.EntryIndex),
            Msg.RetryPreview m => RetryPreview(state, m.Pane),
            Msg.CollapsedGroupsRestored m => (RestoreCollapsedGroups(state, m.Groups), NoEffects),
            Msg.ToggleSplit m => ToggleSplit(state, m.NewPaneView),
            Msg.FocusPane m => (FocusPane(state, m.Pane), NoEffects),
            Msg.SwapPanes => SwapPanes(state),
            Msg.SyncToOtherPane => SyncToOtherPane(state),
            Msg.CopyToOtherPane m => CopyToOtherPane(state, m.IsMove),
            Msg.SendToWindow => SendToWindow(state),
            Msg.BeginSearch => BeginSearch(state),
            Msg.SearchTextChanged m => ChangeSearch(state, q => q.WithText(m.Text)),
            Msg.SearchStep m => (SearchStep(state, m.Delta), NoEffects),
            Msg.ToggleSearchRegex => ChangeSearch(state, q => q.AsRegex(!q.IsRegex)),
            Msg.EndSearch m => EndSearch(state, state.Focused.Id, m.Restore, NoEffects),
            Msg.BeginLeap => BeginLeap(state),
            Msg.LeapTextChanged m => LeapTextChanged(state, m.Text),
            Msg.LeapStepIn => LeapStepIn(state),
            Msg.LeapStepOut => (LeapStepOut(state), NoEffects),
            Msg.LeapToRoot => (LeapToRoot(state), NoEffects),
            Msg.EndLeap m => EndLeap(state, state.Focused.Id, m.Restore, NoEffects),
            Msg.MigemoExpanded m => MigemoExpanded(state, m.Word, m.Pattern),
            Msg.NewTab => NewTab(state),
            Msg.RestoreSession m => RestoreSession(state, m.Session),
            Msg.CloseTab m => CloseTab(state, m.Id),
            Msg.ActivateTab m => ActivateTab(state, m.Id),
            Msg.CycleTab m => CycleTab(state, m.Delta),
            Msg.ActivateTabAt m => ActivateTabAt(state, m.Index),
            Msg.MoveTab m => (MoveTab(state, m.Id, m.ToIndex), NoEffects),
            Msg.ToggleTabBar => (
                state with { TabBarHidden = !state.TabBarHidden }, [new Effect.SetTabBarHidden(!state.TabBarHidden)]),
            _ => (state, NoEffects),
        };
    }

    private static AppState LeaveSortMode(AppState state) =>
        state.InputMode == InputMode.Normal ? state : state with { InputMode = InputMode.Normal };

    /// <summary>
    /// Where opening <paramref name="entry"/> from <paramref name="column"/> leads: the row's own
    /// <see cref="Entry.Target"/> when it has one (a favorite or pinned share pointing outside the
    /// column), otherwise derived from the column's location.
    /// </summary>
    private static Location ChildLocation(Column column, Entry entry) =>
        entry.Target ?? column.Location.Child(entry.Name);

    /// <summary>
    /// The filesystem path of <paramref name="entry"/> as shown in <paramref name="column"/>, or
    /// <c>null</c> when it has none (a row inside a location that is not backed by the filesystem).
    /// </summary>
    private static string? EntryPath(Column column, Entry entry) => column.PathOf(entry);

    private static AppState MoveCursor(AppState state, ColumnRef at, int delta)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (column.Cursor == -1)
        {
            return state;
        }

        var next = Math.Clamp(column.Cursor + delta, 0, column.Entries.Length - 1);
        return next == column.Cursor ? state : state.WithColumn(at, column with { Cursor = next });
    }

    private static AppState MoveCursorTo(AppState state, ColumnRef at, int index)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (column.Cursor == -1)
        {
            return state;
        }

        var next = Math.Clamp(index, 0, column.Entries.Length - 1);
        return next == column.Cursor ? state : state.WithColumn(at, column with { Cursor = next });
    }

    private static AppState FocusColumn(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is null || state.PaneOf(at.Pane) is not { } pane)
        {
            return state;
        }

        return pane.FocusedColumn == at.Index ? state : state.WithPane(pane with { FocusedColumn = at.Index });
    }

    private static (AppState, IReadOnlyList<Effect>) EnterDirectory(
        AppState state, ColumnRef at, int entryIndex, bool focusChild, bool openFile = true)
    {
        if (state.ColumnAt(at) is not { } column || state.PaneOf(at.Pane) is not { } pane)
        {
            return (state, NoEffects);
        }

        if (entryIndex < 0 || entryIndex >= column.Entries.Length)
        {
            return (state, NoEffects);
        }

        var entry = column.Entries[entryIndex];
        if (entry.Kind is EntryKind.File or EntryKind.Header)
        {
            var fileTruncated = TakeColumns(pane.Columns, at.Index + 1);
            fileTruncated = fileTruncated.SetItem(at.Index, column with { Cursor = entryIndex });
            var fileState = state.WithPane(pane with { Columns = fileTruncated, FocusedColumn = at.Index });

            if (!openFile || entry.Kind != EntryKind.File || EntryPath(column, entry) is not { } filePath)
            {
                return (fileState, NoEffects);
            }

            // A disc image is a container the filesystem cannot open, so opening it means asking the
            // shell to make it one - after which it is an ordinary drive like any other. Anything
            // else opens the way double-clicking it in Explorer would.
            return IsDiscImage(entry.Name)
                ? (fileState, new Effect[] { new Effect.MountImage(filePath) })
                : (fileState, new Effect[] { new Effect.OpenWithDefaultApp(filePath) });
        }

        var childLocation = ChildLocation(column, entry);
        var childIndex = at.Index + 1;

        // The column beside the cursor is usually already showing this - it opened the moment the
        // cursor landed here. Entering then means moving into it, not throwing away a loaded listing
        // and reading it again, which would flash 読み込み中… over contents already on screen.
        if (childIndex < pane.Columns.Length && pane.Columns[childIndex].Location == childLocation)
        {
            var wantedFocus = focusChild ? childIndex : at.Index;
            if (column.Cursor == entryIndex && pane.FocusedColumn == wantedFocus)
            {
                return (state, NoEffects);
            }

            var reused = pane.Columns.SetItem(at.Index, column with { Cursor = entryIndex });
            return (
                state.WithPane(pane with { Columns = reused, FocusedColumn = wantedFocus }),
                NoEffects);
        }

        var truncated = TakeColumns(pane.Columns, at.Index + 1);
        truncated = truncated.SetItem(at.Index, column with { Cursor = entryIndex });

        var newColumnIndex = truncated.Length;
        var newColumn = new Column(childLocation, Entries: [], Cursor: -1, Load: LoadState.Loading);
        var newState = state.WithPane(pane with
        {
            Columns = truncated.Add(newColumn),
            FocusedColumn = focusChild ? newColumnIndex : at.Index,
        });
        return (newState, [new Effect.ReadDirectory(pane.Ref(newColumnIndex), childLocation)]);
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a disc image the shell can mount without elevation.
    /// </summary>
    /// <remarks>
    /// ISO only. <c>Windows.IsoFile</c> registers the <c>mount</c> verb for it; VHD and VHDX go
    /// through <c>AttachVirtualDisk</c>, which needs an administrator, so offering it here would
    /// produce a prompt or a silent failure rather than a mounted drive.
    /// </remarks>
    private static bool IsDiscImage(string name) =>
        name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Re-derives the focused pane's columns under <paramref name="view"/>, keeping each cursor on
    /// the entry it was on rather than the position, and persists the new view.
    /// </summary>
    /// <remarks>
    /// Nothing is read again. The full listing is already in <see cref="Column.AllEntries"/>, which
    /// is what that field is for: changing the order is a rearrangement of data in hand, instant
    /// even on a network share or a directory with a hundred thousand files in it.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) Rederive(AppState state, ViewOptions view)
    {
        var pane = state.Focused;
        var next = state.WithPane(pane with { Columns = RederiveColumns(pane.Columns, view), View = view });
        return (next, new Effect[] { PaneViews(next) });
    }

    /// <summary>Every pane's view options, top first, as the effect that persists them.</summary>
    private static Effect.SetPaneViews PaneViews(AppState state)
    {
        var views = ImmutableArray.CreateBuilder<ViewOptions>(state.Panes.Length);
        foreach (var pane in state.Panes)
        {
            views.Add(pane.View);
        }

        return new Effect.SetPaneViews(views.MoveToImmutable());
    }

    /// <summary>
    /// Applies the view options the user had when the app last ran (<see cref="Msg.ViewRestored"/>)
    /// to <paramref name="paneId"/> alone, without persisting it back - unlike <see cref="Rederive"/>,
    /// this view came <em>from</em> storage. Unknown pane: returns <paramref name="state"/> unchanged.
    /// </summary>
    private static AppState RestoreView(AppState state, PaneId paneId, ViewOptions view)
    {
        if (state.PaneOf(paneId) is not { } pane)
        {
            return state;
        }

        return state.WithPane(pane with { Columns = RederiveColumns(pane.Columns, view), View = view });
    }

    /// <summary>Re-derives every column under <paramref name="view"/>. Shared by <see cref="Rederive"/> and <see cref="RestoreView"/>.</summary>
    private static ImmutableArray<Column> RederiveColumns(ImmutableArray<Column> columns, ViewOptions view)
    {
        var rederived = ImmutableArray.CreateBuilder<Column>(columns.Length);
        foreach (var column in columns)
        {
            rederived.Add(column.WithView(view));
        }

        return rederived.MoveToImmutable();
    }

    /// <summary>
    /// Opens the editor on the row under the cursor, where renaming means anything.
    /// </summary>
    /// <remarks>
    /// Refused for a header, a drive, and anything in the drive pane - that pane holds places, and
    /// renaming a favorite would mean renaming the folder it points at, which is not what the row
    /// looks like it is offering.
    /// </remarks>
    private static AppState BeginRename(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (column.Location is Location.Drives || column.Cursor < 0 || column.Cursor >= column.Entries.Length)
        {
            return state;
        }

        var entry = column.Entries[column.Cursor];
        return entry.Kind is EntryKind.Header or EntryKind.Drive
            ? state
            : state with { Rename = new RenameState(at, column.Location, entry.Name) };
    }

    /// <summary>
    /// Turns a typed name into a rename, or into the reason it cannot be one.
    /// </summary>
    /// <remarks>
    /// The checks that can be made without touching the disk are made here, so the answer is
    /// immediate and the editor keeps the text. Whether the name is already taken is not one of
    /// them - only the filesystem knows that, and asking first would be a race anyway.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) SubmitRename(AppState state, string newName)
    {
        if (state.Rename is not { } editing)
        {
            return (state, NoEffects);
        }

        // The editor is pinned to the folder it opened in. If that column is gone or another folder
        // has moved into its index, renaming "the same name" there would hit the wrong file - close
        // the editor and say so instead of acting on, or silently ignoring, the submission.
        if (state.ColumnAt(editing.At) is not { } column || column.Location != editing.Location)
        {
            return (state with { Rename = null, Notice = "名前を変更するフォルダーが変わったため中止しました" }, NoEffects);
        }

        var trimmed = newName.Trim();
        if (trimmed.Length == 0)
        {
            return (state with { Rename = editing with { Error = "名前を入力してください" } }, NoEffects);
        }

        if (string.Equals(trimmed, editing.EntryName, StringComparison.Ordinal))
        {
            // Nothing to do, and nothing to complain about: closing is the right answer.
            return (state with { Rename = null }, NoEffects);
        }

        if (trimmed.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            return (
                state with { Rename = editing with { Error = @"名前に使えない文字があります: \ / : * ? "" < > |" } },
                NoEffects);
        }

        return (
            state with { Rename = editing with { Error = null } },
            new Effect[] { new Effect.RenameEntry(editing.At, column.Location, editing.EntryName, trimmed) });
    }

    /// <summary>
    /// Whether <paramref name="editing"/> is the editor a rename answer belongs to. The answer can
    /// come after that editor was given up and another one opened.
    /// </summary>
    private static bool Answers(RenameState editing, ColumnRef at, Location location, string oldName) =>
        editing.At == at
        && editing.Location == location
        && string.Equals(editing.EntryName, oldName, StringComparison.Ordinal);

    private static AppState RenameFailed(AppState state, ColumnRef at, Location location, string oldName, string error) =>
        state.Rename is { } editing && Answers(editing, at, location, oldName)
            ? state with { Rename = editing with { Error = error } }
            : state with { Notice = error };

    private static (AppState, IReadOnlyList<Effect>) RenameCompleted(
        AppState state, ColumnRef at, Location location, string oldName, string newName)
    {
        // Another row's editor stays open, and the cursor stays where it is under it.
        var other = state.Rename is { } editing && !Answers(editing, at, location, oldName);
        var closed = other ? state : state with { Rename = null };
        var (renamed, first) = RereadColumn(closed, at, location, reveal: other ? null : newName);

        // The same folder shown anywhere else is stale too; do not leave it to the file watcher.
        var (all, others) = RereadWhere(renamed, (r, c) => r != at && c.Location == location);
        if (others.Count == 0)
        {
            return (all, first);
        }

        var effects = new List<Effect>(first);
        effects.AddRange(others);
        return (all, effects);
    }

    /// <summary>
    /// Asks for a new folder where the column is pointing. Refused where there is no such place -
    /// the drive pane holds places, not files, and the recycle bin is not somewhere to put things.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) CreateFolder(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        return column.Location is Location.RealDirectory
            ? (state, new Effect[] { new Effect.CreateFolder(at, column.Location) })
            : (state with { Notice = "ここにはフォルダーを作れません" }, NoEffects);
    }

    /// <summary>
    /// Asks for a new folder inside the folder the cursor is on, or in the column's own folder when
    /// the cursor is on a file or nothing. The folder's column is made sure to be open beside the
    /// cursor, so the new row has somewhere to appear.
    /// </summary>
    /// <remarks>
    /// A row in the recycle bin is refused even though its path is an ordinary directory: the bin is
    /// not somewhere to put things, and neither is a folder lying in it.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) CreateFolderAtCursor(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column
            || column.Location is Location.RecycleBin
            || column.Cursor < 0
            || column.Cursor >= column.Entries.Length
            || column.Entries[column.Cursor] is not { Kind: EntryKind.Directory or EntryKind.Drive } entry
            || ChildLocation(column, entry) is not Location.RealDirectory folder)
        {
            return CreateFolder(state, at);
        }

        var (opened, reads) = EnterDirectory(state, at, column.Cursor, focusChild: false, openFile: false);
        var effects = new List<Effect>(reads) { new Effect.CreateFolder(at with { Index = at.Index + 1 }, folder) };
        return (opened, effects);
    }

    /// <summary>
    /// Re-reads one column, optionally putting the cursor on <paramref name="reveal"/> once it is
    /// there. Ignores a report about a column that has since moved elsewhere.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) RereadColumn(
        AppState state, ColumnRef at, Location location, string? reveal)
    {
        if (state.ColumnAt(at) is not { } column || column.Location != location)
        {
            return (state, NoEffects);
        }

        var loading = state.WithColumn(at, column with { Load = LoadState.Loading });
        return (
            loading with { RevealTarget = reveal is null ? null : new Reveal(reveal, at, location) },
            new Effect[] { new Effect.ReadDirectory(at, location) });
    }

    private static AppState GoToParent(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is null || at.Index == 0 || state.PaneOf(at.Pane) is not { } pane)
        {
            return state;
        }

        return state.WithPane(pane with { FocusedColumn = at.Index - 1 });
    }

    private static (AppState, IReadOnlyList<Effect>) Refresh(AppState state)
    {
        return RereadWhere(state, (_, _) => true);
    }

    private static AppState DirectoryLoaded(
        AppState state, ColumnRef at, Location location, ImmutableArray<Entry> entries)
    {
        if (state.ColumnAt(at) is not { } column || state.PaneOf(at.Pane) is not { } pane)
        {
            return state;
        }

        if (column.Location != location)
        {
            return state;
        }

        // Marks carry from everything the column knew, not just what was on screen, so a refresh
        // does not quietly drop the marks of rows the view happened to be hiding.
        var carried = CarryMarks(column.AllEntries, entries);
        var updated = column.WithAllEntries(carried, pane.View) with
        {
            Load = LoadState.Loaded,
            ErrorMessage = null,
        };

        // Something was waiting for this listing to exist before it could be pointed at - the drive
        // a disc image was just mounted as. Now that its row is here, put the cursor on it.
        var revealed = state.RevealTarget is { } target
            && (target.At is null || target.At == at)
            && target.Location == location
            ? IndexOfName(updated.Entries, target.Name)
            : -1;
        if (revealed >= 0)
        {
            var revealedColumns = pane.Columns.SetItem(at.Index, updated with { Cursor = revealed });
            return state.WithPane(pane with { Columns = revealedColumns, FocusedColumn = at.Index }) with { RevealTarget = null };
        }

        // Otherwise, if this is somewhere the user has been, put the cursor back where they left it.
        // Only for a column that had none: re-reading a column the user is standing in must not move
        // their cursor, and WithAllEntries has already kept it on its entry.
        if (column.Cursor < 0 && state.RecallCursor(location) is { } recalled)
        {
            var index = IndexOfName(updated.Entries, recalled);
            if (index >= 0)
            {
                return state.WithColumn(at, updated with { Cursor = index });
            }
        }

        return state.WithColumn(at, updated);
    }

    /// <summary>Index of the entry called <paramref name="name"/>, or -1.</summary>
    private static int IndexOfName(ImmutableArray<Entry> entries, string name)
    {
        for (var i = 0; i < entries.Length; i++)
        {
            if (string.Equals(entries[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Carries <see cref="Entry.IsMarked"/> from <paramref name="oldEntries"/> onto
    /// <paramref name="newEntries"/> by exact (ordinal) <see cref="Entry.Name"/> match, so a shell
    /// op's post-completion <see cref="Msg.Refresh"/> does not silently drop the user's marks.
    /// Entries whose name no longer exists simply drop their mark.
    /// </summary>
    private static ImmutableArray<Entry> CarryMarks(ImmutableArray<Entry> oldEntries, ImmutableArray<Entry> newEntries)
    {
        var markedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in oldEntries)
        {
            if (entry.IsMarked)
            {
                markedNames.Add(entry.Name);
            }
        }

        if (markedNames.Count == 0)
        {
            return newEntries;
        }

        var carried = ImmutableArray.CreateBuilder<Entry>(newEntries.Length);
        foreach (var entry in newEntries)
        {
            carried.Add(markedNames.Contains(entry.Name) ? entry with { IsMarked = true } : entry);
        }

        return carried.MoveToImmutable();
    }

    private static AppState DirectoryLoadFailed(AppState state, ColumnRef at, Location location, string error)
    {
        // The listing a reveal was waiting for is not coming: drop it so it cannot jump a later one.
        if (state.RevealTarget is { At: { } scope } waiting && scope == at && waiting.Location == location)
        {
            state = state with { RevealTarget = null };
        }

        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (column.Location != location)
        {
            return state;
        }

        var updated = column with { Load = LoadState.Error, ErrorMessage = error };
        return state.WithColumn(at, updated);
    }

    private static (AppState, IReadOnlyList<Effect>) DeleteEntry(
        AppState state, ColumnRef at, int entryIndex, bool permanent)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if (entryIndex < 0 || entryIndex >= column.Entries.Length)
        {
            return (state, NoEffects);
        }

        var entry = column.Entries[entryIndex];

        // In the drive pane Delete removes the row, never what it points at. Only something the user
        // added is theirs to remove; a drive or a known folder is simply there.
        if (!AllowsDeletion(column))
        {
            return entry.IsRemovable
                ? (state, new Effect[] { new Effect.SetPinned(entry.Name, Pin: false) })
                : (state, NoEffects);
        }

        if (entry.Kind is EntryKind.Drive or EntryKind.Header)
        {
            return (state, NoEffects);
        }

        if (EntryPath(column, entry) is not { } targetFullPath)
        {
            return (state, NoEffects);
        }

        var newState = state.WithColumn(at, column with { Load = LoadState.Loading });
        return (newState, [new Effect.DeleteToRecycleBin(at, column.Location, [targetFullPath], permanent)]);
    }

    /// <summary>
    /// Applies <paramref name="change"/> to every entry the column knows about, visible or not, and
    /// re-derives the visible list.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Mark state is recorded on <see cref="Column.AllEntries"/> rather than on the visible list, so
    /// that a mark survives its row being hidden and returns when the row does. Writing it to the
    /// visible list instead would silently drop marks every time the view narrowed. The cost is the
    /// same single array copy the previous <c>SetItem</c> made.
    /// </para>
    /// <para>
    /// Callers identify their target by <em>instance</em>, not by name. Deriving the visible list
    /// carries the same <see cref="Entry"/> objects across, so reference identity is exact and needs
    /// no assumption that names are unique - which holds for a directory listing but would not for a
    /// set of search results gathered from several directories at once.
    /// </para>
    /// </remarks>
    /// <summary>Whether any entry in <paramref name="entries"/> carries a mark.</summary>
    private static bool AnyMarked(ImmutableArray<Entry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.IsMarked)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The first <paramref name="length"/> columns, clamped to what <paramref name="columns"/> holds.
    /// </summary>
    private static ImmutableArray<Column> TakeColumns(ImmutableArray<Column> columns, int length)
    {
        var kept = Math.Clamp(length, 0, columns.Length);
        return kept == columns.Length ? columns : columns.RemoveRange(kept, columns.Length - kept);
    }

    private static Column WithMarkChange(Column column, ViewOptions view, Func<Entry, Entry> change)
    {
        var updated = ImmutableArray.CreateBuilder<Entry>(column.AllEntries.Length);
        foreach (var entry in column.AllEntries)
        {
            updated.Add(change(entry));
        }

        return column.WithAllEntries(updated.MoveToImmutable(), view);
    }

    /// <summary>
    /// Whether rows in <paramref name="column"/> can be marked at all.
    /// </summary>
    /// <remarks>
    /// Marks exist to gather a set of files for one operation - copy, move, delete. The drive pane
    /// holds places rather than files, and none of those operations means anything applied to a
    /// drive or a favorite, so there is nothing for a mark there to feed. Refusing it also leaves
    /// Space free to mean the one thing it should mean in that pane: collapse the section.
    /// </remarks>
    private static bool AllowsMarks(Column column) => column.Location is not Location.Drives;

    /// <summary>
    /// Whether rows in <paramref name="column"/> can be deleted.
    /// </summary>
    /// <remarks>
    /// The drive pane holds places, not files. A favorite is a pointer to a folder, and Delete on it
    /// means "stop showing this here" - never "recycle what it points at". Leaving the ordinary path
    /// open was briefly real: favorites arrive as Directory rows, so Delete on ホーム resolved to
    /// the profile path and would have recycled the whole of <c>C:\Users\user</c>.
    /// </remarks>
    private static bool AllowsDeletion(Column column) => column.Location is not Location.Drives;

    /// <summary>
    /// Pins whatever <paramref name="at"/> is showing. A column with no filesystem path -
    /// the drive pane itself - has nothing to pin.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) PinFocusedLocation(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column || column.Location.FilesystemPath is not { } path)
        {
            return (state, NoEffects);
        }

        return (state, [new Effect.SetPinned(path, Pin: true)]);
    }

    /// <summary>
    /// Adds the folder under the cursor to the drive pane. Only a row you could open is a place -
    /// a file is not, and neither is a header.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) PinEntryAtCursor(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if (column.Cursor < 0 || column.Cursor >= column.Entries.Length)
        {
            return (state, NoEffects);
        }

        var entry = column.Entries[column.Cursor];
        if (entry.Kind is not (EntryKind.Directory or EntryKind.Drive) ||
            EntryPath(column, entry) is not { } path)
        {
            return (state, NoEffects);
        }

        return (state, [new Effect.SetPinned(path, Pin: true)]);
    }

    /// <summary>
    /// Collapses or expands the section headed by <paramref name="entryIndex"/>, leaving the cursor
    /// where it was.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) ToggleSection(AppState state, ColumnRef at, int entryIndex)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if (entryIndex < 0 || entryIndex >= column.Entries.Length)
        {
            return (state, NoEffects);
        }

        var entry = column.Entries[entryIndex];
        return entry is { Kind: EntryKind.Header, Group: { } group }
            ? Collapse(state, at, column, group)
            : (state, NoEffects);
    }

    /// <summary>
    /// Applies a section toggle and asks for the result to be remembered, so the pane comes back the
    /// way it was left.
    /// </summary>
    /// <remarks>
    /// Only the drive pane is persisted. It is the one pane whose sections are the same every run;
    /// remembering a collapse in a listing that will not exist next time would be storage that can
    /// never be used.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) Collapse(
        AppState state, ColumnRef at, Column column, string group)
    {
        var toggled = column.ToggleGroup(group, state.ViewAt(at));
        if (column.Location is not Location.Drives)
        {
            return (state.WithColumn(at, toggled), NoEffects);
        }

        // One remembered set for every drive list: a section collapsed in one pane is collapsed in
        // the other, so the two cannot disagree about what is persisted.
        return (
            WithCollapsedGroupsInAllDriveLists(state, toggled.CollapsedGroups),
            new Effect[] { new Effect.SetCollapsedGroups([.. toggled.CollapsedGroups]) });
    }

    /// <summary>
    /// Applies <paramref name="groups"/> as the collapsed set of every drive list in every pane, those
    /// of parked and closed tabs included: there is one remembered set.
    /// </summary>
    private static AppState WithCollapsedGroupsInAllDriveLists(AppState state, ImmutableHashSet<string> groups)
    {
        var panes = WithCollapsedGroups(state.Panes, groups);
        var others = WithCollapsedGroups(state.OtherTabs, groups);
        var closed = WithCollapsedGroups(state.ClosedTabs, groups);
        return panes == state.Panes && others == state.OtherTabs && closed == state.ClosedTabs
            ? state
            : state with { Panes = panes, OtherTabs = others, ClosedTabs = closed };
    }

    private static ImmutableArray<Workspace> WithCollapsedGroups(
        ImmutableArray<Workspace> tabs, ImmutableHashSet<string> groups)
    {
        var result = tabs;
        for (var t = 0; t < tabs.Length; t++)
        {
            var panes = WithCollapsedGroups(tabs[t].Panes, groups);
            if (panes != tabs[t].Panes)
            {
                result = result.SetItem(t, tabs[t] with { Panes = panes });
            }
        }

        return result;
    }

    private static ImmutableArray<Pane> WithCollapsedGroups(ImmutableArray<Pane> panes, ImmutableHashSet<string> groups)
    {
        var result = panes;
        for (var p = 0; p < panes.Length; p++)
        {
            var pane = panes[p];
            var columns = pane.Columns;
            for (var i = 0; i < columns.Length; i++)
            {
                if (columns[i].Location is Location.Drives)
                {
                    columns = columns.SetItem(i, columns[i].WithCollapsedGroups(groups, pane.View));
                }
            }

            if (columns != pane.Columns)
            {
                result = result.SetItem(p, pane with { Columns = columns });
            }
        }

        return result;
    }

    /// <summary>
    /// Re-collapses the sections the user had collapsed last time, once the drive pane has loaded.
    /// </summary>
    /// <remarks>
    /// Silently ignores a group name that no longer matches any section - a stored setting is a
    /// wish, not a claim about what exists, and <see cref="Column.WithView"/> simply hides nothing
    /// for it. Applies to every drive list in every pane, whichever column triggered it: every drive
    /// list shares one collapsed set, and the restore happens once per process, so it must not be
    /// lost because the column that was read first has since been replaced.
    /// </remarks>
    private static AppState RestoreCollapsedGroups(AppState state, ImmutableArray<string> groups) =>
        WithCollapsedGroupsInAllDriveLists(state, [.. groups]);

    /// <summary>
    /// Re-reads every column showing the drive pane, after the pinned places changed underneath it.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) ReloadDrivePanes(AppState state) =>
        RereadWhere(state, (_, column) => column.Location is Location.Drives);

    private static AppState ToggleMark(AppState state, ColumnRef at, int entryIndex)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (entryIndex < 0 || entryIndex >= column.Entries.Length || !AllowsMarks(column))
        {
            return state;
        }

        var target = column.Entries[entryIndex];
        if (target.Kind == EntryKind.Header)
        {
            return state;
        }

        var updated = WithMarkChange(
            column, state.ViewAt(at), e => ReferenceEquals(e, target) ? e with { IsMarked = !e.IsMarked } : e);
        return state.WithColumn(at, updated with { Cursor = entryIndex });
    }

    /// <summary>
    /// Space: acts on the row under the cursor, which is a mark almost everywhere and a section
    /// collapse on a header.
    /// </summary>
    /// <remarks>
    /// The branch lives here rather than in the App so that the decision stays with the state that
    /// knows what the row is. The two meanings never compete: a header cannot be marked, and the one
    /// pane that has headers does not have marks either.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) ToggleMarkAtCursor(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if (column.Cursor < 0 || column.Cursor >= column.Entries.Length)
        {
            return (state, NoEffects);
        }

        var target = column.Entries[column.Cursor];
        if (target.Kind == EntryKind.Header)
        {
            return target.Group is { } group
                ? Collapse(state, at, column, group)
                : (state, NoEffects);
        }

        if (!AllowsMarks(column))
        {
            return (state, NoEffects);
        }

        var updated = WithMarkChange(
            column, state.ViewAt(at), e => ReferenceEquals(e, target) ? e with { IsMarked = !e.IsMarked } : e);

        // Advancing past the row you just marked is what makes marking a run of files one keypress
        // each. Skips a header, which is never a mark target.
        var nextCursor = AdvancePastHeaders(updated.Entries, column.Cursor + 1);
        return (state.WithColumn(at, updated with { Cursor = nextCursor }), NoEffects);
    }

    /// <summary>
    /// First markable row at or after <paramref name="from"/>, clamped into range.
    /// </summary>
    private static int AdvancePastHeaders(ImmutableArray<Entry> entries, int from)
    {
        var index = Math.Clamp(from, 0, entries.Length - 1);
        while (index < entries.Length - 1 && entries[index].Kind == EntryKind.Header)
        {
            index++;
        }

        return index;
    }

    private static AppState ClearMarks(AppState state, ColumnRef at)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        // Clears hidden marks too: Esc means "nothing is marked", and leaving marks alive on rows
        // the user cannot see would make them reappear the next time the view widened.
        if (!AnyMarked(column.AllEntries))
        {
            return state;
        }

        var updated = WithMarkChange(column, state.ViewAt(at), e => e.IsMarked ? e with { IsMarked = false } : e);
        return state.WithColumn(at, updated);
    }

    private static (AppState, IReadOnlyList<Effect>) DeleteMarked(AppState state, ColumnRef at, bool permanent)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if (!AllowsDeletion(column))
        {
            return (state, NoEffects);
        }

        var targets = ImmutableArray.CreateBuilder<string>();
        foreach (var entry in column.Entries)
        {
            if (!entry.IsMarked || entry.Kind is EntryKind.Drive or EntryKind.Header)
            {
                continue;
            }

            if (EntryPath(column, entry) is { } path)
            {
                targets.Add(path);
            }
        }

        if (targets.Count == 0)
        {
            return (state, NoEffects);
        }

        var newState = state.WithColumn(at, column with { Load = LoadState.Loading });
        return (
            newState,
            [new Effect.DeleteToRecycleBin(at, column.Location, targets.ToImmutable(), permanent)]);
    }

    private static AppState MarkRange(AppState state, ColumnRef at, int fromIndex, int toIndex, bool additive)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (column.Entries.Length == 0 || !AllowsMarks(column))
        {
            return state;
        }

        var lastIndex = column.Entries.Length - 1;
        var from = Math.Clamp(Math.Min(fromIndex, toIndex), 0, lastIndex);
        var to = Math.Clamp(Math.Max(fromIndex, toIndex), 0, lastIndex);
        var clampedTo = Math.Clamp(toIndex, 0, lastIndex);

        // The range is expressed in visible rows, so the rows it covers are collected here and
        // applied to every entry below. A non-additive drag clears marks outside the range, hidden
        // ones included - a rubber band means "these and only these".
        var inRange = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var i = from; i <= to; i++)
        {
            if (column.Entries[i].Kind != EntryKind.Header)
            {
                inRange.Add(column.Entries[i]);
            }
        }

        var updated = WithMarkChange(column, state.ViewAt(at), e =>
        {
            if (inRange.Contains(e))
            {
                return e.IsMarked ? e : e with { IsMarked = true };
            }

            return additive || !e.IsMarked ? e : e with { IsMarked = false };
        });

        return state.WithColumn(at, updated with { Cursor = clampedTo });
    }

    private static (AppState, IReadOnlyList<Effect>) DropFiles(
        AppState state, ColumnRef at, int targetEntryIndex, ImmutableArray<string> paths, bool shiftHeld, bool ctrlHeld)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if (paths.IsDefaultOrEmpty)
        {
            return (state, NoEffects);
        }

        // Dropping into the drive pane adds places rather than copying files - there is nowhere in
        // it to copy *to*. Dropping onto a row inside it still means that row, so a folder dragged
        // onto a favorite is copied into it as anywhere else; only the pane itself and its headers
        // mean "put this here".
        if (column.Location is Location.Drives && IsPaneBackgroundOrHeader(column, targetEntryIndex))
        {
            var pins = new Effect[paths.Length];
            for (var i = 0; i < paths.Length; i++)
            {
                pins[i] = new Effect.SetPinned(paths[i], Pin: true);
            }

            return (state, pins);
        }

        var dest = ResolveDropDest(column, targetEntryIndex);
        if (dest is null)
        {
            return (state, NoEffects);
        }

        var filtered = FilterDropSources(dest, paths);
        if (filtered.Length == 0)
        {
            return (state, NoEffects);
        }

        var isMove = shiftHeld || (!ctrlHeld && SameVolume(dest, filtered[0]));

        var newState = state.WithColumn(at, column with { Load = LoadState.Loading });
        return (newState, [new Effect.ShellCopyOrMove(at, column.Location, dest, filtered, isMove)]);
    }

    /// <summary>
    /// Whether a drop at <paramref name="targetEntryIndex"/> landed on the pane itself rather than
    /// on one of its rows - the background, or a section header, which is a label and not a place.
    /// </summary>
    private static bool IsPaneBackgroundOrHeader(Column column, int targetEntryIndex) =>
        targetEntryIndex < 0
        || targetEntryIndex >= column.Entries.Length
        || column.Entries[targetEntryIndex].Kind == EntryKind.Header;

    /// <summary>
    /// Resolves where a drop onto <paramref name="column"/> should land: the path of
    /// <paramref name="targetEntryIndex"/> when it names a Directory or Drive row, otherwise the
    /// column's own path - unless the column has no filesystem path of its own (the drive list)
    /// and no container row was targeted, which means nothing (returns null).
    /// </summary>
    private static string? ResolveDropDest(Column column, int targetEntryIndex)
    {
        if (targetEntryIndex >= 0 && targetEntryIndex < column.Entries.Length)
        {
            var entry = column.Entries[targetEntryIndex];
            if (entry.Kind is EntryKind.Directory or EntryKind.Drive)
            {
                return EntryPath(column, entry);
            }
        }

        return column.Location.FilesystemPath;
    }

    /// <summary>
    /// Drops any source that would be a no-op relative to <paramref name="dest"/>: already located
    /// there (its parent equals <paramref name="dest"/>), the destination itself, or an ancestor of
    /// the destination (which would make the transfer recursive). Comparisons are
    /// case-insensitive and ignore a trailing path separator.
    /// </summary>
    private static ImmutableArray<string> FilterDropSources(string dest, ImmutableArray<string> paths)
    {
        var normalizedDest = PathComparisonKey(dest);
        var builder = ImmutableArray.CreateBuilder<string>(paths.Length);

        foreach (var source in paths)
        {
            if (string.IsNullOrEmpty(source))
            {
                continue;
            }

            var normalizedSource = PathComparisonKey(source);

            if (string.Equals(normalizedSource, normalizedDest, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parent = TryGetDirectoryName(source);
            if (parent is not null
                && string.Equals(PathComparisonKey(parent), normalizedDest, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (normalizedDest.StartsWith(
                    normalizedSource + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            builder.Add(source);
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// A key for comparing two paths for "same directory", not a path.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Trailing separators are dropped so that <c>C:\Users\</c> and <c>C:\Users</c> compare equal.
    /// That also turns a bare drive root <c>C:\</c> into <c>C:</c>, which Windows would read as a
    /// *relative* path (the current directory on drive C) if it were ever used as one - so it must
    /// not be. Every caller compares the result and discards it; nothing builds a path from it.
    /// The name says so, to keep it that way.
    /// </para>
    /// <para>
    /// <c>/</c> becomes <c>\</c>, so a path written with forward slashes (a favorite target, say)
    /// compares equal to the same path written the Windows way. This is string work only:
    /// <c>\\?\</c> prefixes, 8.3 short names and junction aliases are out of scope, since resolving
    /// them needs the filesystem and Core has none.
    /// </para>
    /// </remarks>
    private static string PathComparisonKey(string path) => path.Replace('/', '\\').TrimEnd('\\');

    /// <summary>Whether <paramref name="dest"/> is <paramref name="source"/> itself or lies inside it.</summary>
    private static bool IsSameOrInside(string dest, string source)
    {
        var d = PathComparisonKey(dest);
        var s = PathComparisonKey(source);
        return string.Equals(d, s, StringComparison.OrdinalIgnoreCase)
            || d.StartsWith(s + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetDirectoryName(string path)
    {
        try
        {
            return System.IO.Path.GetDirectoryName(path);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Explorer's default transfer kind: move within a volume, copy across volumes.</summary>
    private static bool SameVolume(string dest, string firstSource)
    {
        try
        {
            return string.Equals(
                System.IO.Path.GetPathRoot(dest),
                System.IO.Path.GetPathRoot(firstSource),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static (AppState, IReadOnlyList<Effect>) ShellOpCompleted(
        AppState state, ColumnRef at, Location columnLocation, ImmutableArray<string> affectedDirs)
    {
        // A move/delete changes directories beyond the one the operation completed against
        // (its destination, and - for a move - its sources' parents), and any of those may be
        // visible as another column (e.g. dragging a file out of column 3 into column 2). Only
        // re-read columns actually affected, plus the completing column itself (belt and
        // braces) while it still shows the location the operation ran against; columns showing an
        // unrelated directory are left alone. The completing column may be gone (its pane closed
        // or its chain truncated) - the disk changed regardless, so affected folders are still
        // re-read. Marks survive via the name-match carry-over in DirectoryLoaded.
        return RereadWhere(
            state,
            (r, c) => (r == at && c.Location == columnLocation) || IsAffectedDirectory(c.Location, affectedDirs));
    }

    /// <summary>
    /// Whether <paramref name="columnLocation"/> matches one of <paramref name="affectedDirs"/>,
    /// case-insensitively and ignoring a trailing path separator (so e.g. <c>C:\</c> and <c>C:</c>
    /// style roots still compare equal). A location with no filesystem path of its own - the drive
    /// list - never matches, since these are filesystem directories that changed.
    /// </summary>
    private static bool IsAffectedDirectory(Location columnLocation, ImmutableArray<string> affectedDirs)
    {
        if (affectedDirs.IsDefaultOrEmpty || columnLocation.FilesystemPath is not { } columnPath)
        {
            return false;
        }

        var normalizedColumn = PathComparisonKey(columnPath);
        foreach (var dir in affectedDirs)
        {
            if (string.Equals(normalizedColumn, PathComparisonKey(dir), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static AppState ShellOpFailed(AppState state, ColumnRef at, Location columnLocation, string error)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return state;
        }

        if (column.Location != columnLocation)
        {
            return state;
        }

        var updated = column with { Load = LoadState.Error, ErrorMessage = error };
        return state.WithColumn(at, updated);
    }

    private static (AppState, IReadOnlyList<Effect>) PasteRequested(
        AppState state, ColumnRef at, ImmutableArray<string> sources, bool isMove, string? destOverride = null)
    {
        if (state.ColumnAt(at) is not { } column)
        {
            return (state, NoEffects);
        }

        if ((destOverride ?? column.Location.FilesystemPath) is not { } destDir || sources.IsDefaultOrEmpty)
        {
            return (state, NoEffects);
        }

        var filtered = FilterDropSources(destDir, sources);
        if (filtered.Length == 0)
        {
            return (state, NoEffects);
        }

        var jobId = state.NextJobId;
        var job = new Job(jobId, isMove ? JobKind.Move : JobKind.Copy, filtered, destDir);
        var newState = state with
        {
            Jobs = state.Jobs.Add(job),
            NextJobId = jobId + 1,
            // Any paste - whether or not it consumes the exact paths that were cut - consumes the
            // pending-cut look; keeping it simple rather than trying to diff which paths were pasted.
            // A transfer to the other pane (destOverride) does not touch the clipboard, so the look
            // stays: Ctrl+X then `c` must still leave a later Ctrl+V moving what was cut.
            CutPending = destOverride is null ? [] : state.CutPending,
        };
        return (newState, [new Effect.RunFileJob(jobId, job.Kind, filtered, destDir)]);
    }

    private static int FindJobIndex(ImmutableArray<Job> jobs, int jobId)
    {
        for (var i = 0; i < jobs.Length; i++)
        {
            if (jobs[i].JobId == jobId)
            {
                return i;
            }
        }

        return -1;
    }

    private static AppState JobProgress(
        AppState state, int jobId, int doneFiles, int totalFiles, long doneBytes, long totalBytes, string? currentFile)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return state;
        }

        var updated = state.Jobs[index] with
        {
            Status = JobStatus.Running,
            DoneFiles = doneFiles,
            TotalFiles = totalFiles,
            DoneBytes = doneBytes,
            TotalBytes = totalBytes,
            CurrentFile = currentFile,
        };
        return state with { Jobs = state.Jobs.SetItem(index, updated) };
    }

    /// <summary>
    /// A failed job leaves the task panel like any finished one; its report (when anything was
    /// tried) is the red log line, and the red notice line says why it stopped.
    /// </summary>
    private static AppState JobFailed(AppState state, int jobId, string error)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return state;
        }

        var job = state.Jobs[index];
        var what = job.Kind == JobKind.Move ? "移動" : "コピー";
        return state with { Jobs = state.Jobs.RemoveAt(index), Notice = $"{what}できませんでした: {error}" };
    }

    /// <summary>
    /// Shared handling for <see cref="Msg.JobCompleted"/> and <see cref="Msg.JobCancelled"/>: both
    /// finish a job and refresh every column matching <paramref name="affectedDirs"/>, following
    /// the same re-read mechanism as <see cref="ShellOpCompleted"/>. A finished job leaves
    /// <see cref="AppState.Jobs"/> at once (7d, after rwf's task panel): what it did stays on screen as
    /// its report's log line, so there is nothing to close by hand.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) JobFinished(
        AppState state, int jobId, ImmutableArray<string> affectedDirs)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return (state, NoEffects);
        }

        var stateWithJob = state with { Jobs = state.Jobs.RemoveAt(index) };

        return RereadWhere(stateWithJob, (_, c) => IsAffectedDirectory(c.Location, affectedDirs));
    }

    private static (AppState, IReadOnlyList<Effect>) JobCancelRequested(AppState state, int jobId)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return (state, NoEffects);
        }

        var job = state.Jobs[index];
        if (job.Status is not (JobStatus.Queued or JobStatus.Running))
        {
            return (state, NoEffects);
        }

        return (state, [job.Reversal is { Recycles: true } ? new Effect.CancelRecycle(jobId) : new Effect.CancelJob(jobId)]);
    }

    private static AppState JobDismissed(AppState state, int jobId)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return state;
        }

        var job = state.Jobs[index];
        if (job.Status is not (JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled))
        {
            return state;
        }

        return state with { Jobs = state.Jobs.RemoveAt(index) };
    }

    private static AppState JobConflictAsked(AppState state, int jobId, ConflictItem item)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return state;
        }

        var job = state.Jobs[index];
        if (job.Status is not (JobStatus.Queued or JobStatus.Running or JobStatus.WaitingConflict))
        {
            return state;
        }

        var asked = state with
        {
            Jobs = state.Jobs.SetItem(index, job with { Status = JobStatus.WaitingConflict, Conflict = item }),
        };

        // A refused name comes back with the reason: the box reopens with what was typed (when this
        // job is the one the dialog shows; another asking first keeps the dialog).
        return item.RenameError is not null && asked.AskingJob?.JobId == jobId
            ? asked with { ConflictRename = new ConflictRenameState(jobId, item.AttemptedName ?? string.Empty) }
            : asked;
    }

    private static (AppState, IReadOnlyList<Effect>) JobConflictResolved(
        AppState state, int jobId, ConflictDecision decision, bool toRest, string? newName)
    {
        var index = FindJobIndex(state.Jobs, jobId);
        if (index < 0)
        {
            return (state, NoEffects);
        }

        var job = state.Jobs[index];
        if (job.Status != JobStatus.WaitingConflict
            || (decision == ConflictDecision.Rename && (toRest || string.IsNullOrWhiteSpace(newName))))
        {
            return (state, NoEffects);
        }

        var updated = job with { Status = JobStatus.Running, Conflict = null };
        var newState = state with { Jobs = state.Jobs.SetItem(index, updated), ConflictRename = null };
        var name = decision == ConflictDecision.Rename ? newName!.Trim() : null;
        return (newState, [new Effect.ResolveJobConflict(jobId, decision, toRest, name)]);
    }

    private static AppState ConflictRenameBegin(AppState state) =>
        state.ConflictRename is null && state.AskingJob is { } asking
            ? state with { ConflictRename = new ConflictRenameState(asking.JobId, string.Empty) }
            : state;

    private static (AppState, IReadOnlyList<Effect>) ConflictRenameEnd(AppState state, bool submit)
    {
        if (state.ConflictRename is not { } typing)
        {
            return (state, NoEffects);
        }

        if (!submit)
        {
            return (state with { ConflictRename = null }, NoEffects);
        }

        // Nothing typed: Enter does nothing, the box stays.
        return string.IsNullOrWhiteSpace(typing.Text)
            ? (state, NoEffects)
            : JobConflictResolved(state, typing.JobId, ConflictDecision.Rename, toRest: false, typing.Text);
    }

    /// <summary>
    /// Marks every column whose path matches <paramref name="path"/> - same normalization as
    /// <see cref="IsAffectedDirectory"/> - <see cref="LoadState.Loading"/> and re-requests it. See
    /// <see cref="Msg.ExternalDirectoryChanged"/>'s remarks for why our own jobs/shell ops
    /// harmlessly triggering this too is not special-cased away.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) ExternalDirectoryChanged(AppState state, string path) =>
        RereadWhere(state, (_, column) => IsAffectedDirectory(column.Location, [path]));

    /// <summary>
    /// Marks every column in every pane that <paramref name="shouldReread"/> accepts as
    /// <see cref="LoadState.Loading"/> and requests it again. A directory that changed is stale
    /// wherever it is shown, so this deliberately does not stop at one pane.
    /// </summary>
    /// <remarks>
    /// A pane with a search or Leap open is not re-read: that would move the rows its matches and
    /// filter were computed on. It is marked <see cref="Pane.NeedsRefresh"/> instead, and re-read
    /// whole when the mode closes.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) RereadWhere(
        AppState state, Func<ColumnRef, Column, bool> shouldReread)
    {
        List<Effect>? effects = null;
        var panes = state.Panes;
        var deferred = false;
        for (var p = 0; p < panes.Length; p++)
        {
            var pane = panes[p];
            if (pane.HasMode)
            {
                if (!pane.NeedsRefresh && AnyColumn(pane, shouldReread))
                {
                    panes = panes.SetItem(p, pane with { NeedsRefresh = true });
                    deferred = true;
                }

                continue;
            }

            var columns = pane.Columns;
            for (var i = 0; i < columns.Length; i++)
            {
                var at = pane.Ref(i);
                if (!shouldReread(at, columns[i]))
                {
                    continue;
                }

                columns = columns.SetItem(i, columns[i] with { Load = LoadState.Loading });
                (effects ??= []).Add(new Effect.ReadDirectory(at, columns[i].Location));
            }

            if (columns != pane.Columns)
            {
                panes = panes.SetItem(p, pane with { Columns = columns });
            }
        }

        return effects is null && !deferred
            ? (state, NoEffects)
            : (state with { Panes = panes }, (IReadOnlyList<Effect>?)effects ?? NoEffects);
    }

    private static bool AnyColumn(Pane pane, Func<ColumnRef, Column, bool> predicate)
    {
        for (var i = 0; i < pane.Columns.Length; i++)
        {
            if (predicate(pane.Ref(i), pane.Columns[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Common post-step run after every <see cref="Msg"/> for every pane (see <see cref="Apply"/>):
    /// compares <paramref name="id"/>'s focused column's cursor target (the full path of a File-kind
    /// entry, or <c>null</c> for none/directory/drive/out-of-range) between <paramref name="before"/>
    /// and the pane currently in <paramref name="state"/>. Unchanged - including both sides being
    /// <c>null</c> - leaves <see cref="Pane.Preview"/> untouched, which is what keeps
    /// <see cref="Msg.PreviewLoaded"/>/<see cref="Msg.PreviewFailed"/> (results, not cursor moves)
    /// from re-triggering themselves. A change to a file bumps <see cref="PreviewState.Generation"/>,
    /// sets <see cref="PreviewKind.Loading"/>, and appends <see cref="Effect.LoadPreview"/>; a
    /// change to none/directory/drive bumps the generation and resets to
    /// <see cref="PreviewKind.None"/> with no effect (any in-flight load for the old target is left
    /// to arrive and be discarded by the generation mismatch). A hidden preview has no target, so
    /// hiding clears it and showing loads the file under the cursor. Reads only <c>before</c>, the pane
    /// itself and <see cref="AppState.PreviewHidden"/> (as it was, <paramref name="wasHidden"/>, and as
    /// it is); <see cref="Apply"/> skips it for an untouched pane on that basis.
    /// </summary>
    private static (AppState, IReadOnlyList<Effect>) ReconcilePreview(
        Pane? before, bool wasHidden, PaneId id, AppState state, IReadOnlyList<Effect> effects)
    {
        if (state.PaneOf(id) is not { } pane)
        {
            return (state, effects);
        }

        var oldTarget = (before is null || wasHidden ? default : ResolveCursorFileTarget(before)).Path;
        var (newTarget, originalPath, targetKind) = state.PreviewHidden ? default : ResolveCursorFileTarget(pane);
        if (string.Equals(oldTarget, newTarget, StringComparison.Ordinal))
        {
            return (state, effects);
        }

        var oldPreview = before?.Preview ?? PreviewState.Initial;
        var nextGeneration = pane.Preview.Generation + 1;

        // The cursor moved, so whatever the last notice was replying to is over.
        state = state with { Notice = null };

        // The target moved, so whatever was loading for the previous generation is now destined to
        // be discarded on arrival. Say so, rather than letting it run to completion unnoticed.
        var abandoned = oldPreview.Kind == PreviewKind.Loading
            ? new Effect.CancelPreview(id, oldPreview.Generation)
            : null;

        if (newTarget is null)
        {
            var cleared = state.WithPane(pane with { Preview = PreviewState.Initial with { Generation = nextGeneration } });
            return (cleared, Append(effects, abandoned));
        }

        var loading = state.WithPane(pane with
        {
            Preview = new PreviewState(
                nextGeneration, newTarget, PreviewKind.Loading, Text: null, ImageBytes: [], Error: null)
            {
                OriginalPath = originalPath,
            },
        });

        var withPreviewEffect = Append(
            effects, abandoned, new Effect.LoadPreview(id, nextGeneration, newTarget, targetKind));
        return (loading, withPreviewEffect);
    }

    /// <summary>Returns <paramref name="effects"/> with any non-null <paramref name="extra"/> appended.</summary>
    private static IReadOnlyList<Effect> Append(IReadOnlyList<Effect> effects, params Effect?[] extra)
    {
        if (Array.TrueForAll(extra, e => e is null))
        {
            return effects;
        }

        var combined = new List<Effect>(effects);
        foreach (var effect in extra)
        {
            if (effect is not null)
            {
                combined.Add(effect);
            }
        }

        return combined;
    }

    /// <summary>
    /// The File-kind entry under <paramref name="pane"/>'s focused column's cursor: the full path
    /// to read, and <see cref="Entry.OriginalPath"/> when the row carries one. Both <c>null</c> when
    /// the focused column is out of range, empty, its cursor is on a Directory/Drive/Header, or its
    /// cursor is -1.
    /// </summary>
    private static CursorTarget ResolveCursorFileTarget(Pane pane)
    {
        // Leap moves the cursor at every keystroke; a preview that kept showing an earlier file while
        // it did was the most confusing thing about zrr's Leap. Empty until it ends.
        if (pane.Leap is not null || pane.FocusedColumnOrNull is not { } column)
        {
            return default;
        }

        if (column.Cursor < 0 || column.Cursor >= column.Entries.Length)
        {
            return default;
        }

        var entry = column.Entries[column.Cursor];

        if (entry.Target is Location.RecycleBin)
        {
            // The bin has no path. Its own name identifies it well enough for the one question being
            // asked of it, which is how much is in it.
            return new CursorTarget(Location.RecycleBin.ParsingName, null, PreviewTarget.RecycleBin);
        }

        if (entry.Kind == EntryKind.Drive)
        {
            return new CursorTarget(EntryPath(column, entry), null, PreviewTarget.Volume);
        }

        var path = EntryPath(column, entry);

        // A pinned share is a directory like any other to open, but "how full is it" is the useful
        // thing to say about the share itself - the same question a drive row answers.
        if (entry.Kind == EntryKind.Directory && column.Location is Location.Drives && IsShareRoot(path))
        {
            return new CursorTarget(path, null, PreviewTarget.Volume);
        }

        return entry.Kind == EntryKind.File
            ? new CursorTarget(path, entry.OriginalPath, PreviewTarget.File)
            : default;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a UNC share root - <c>\\server\share</c> and nothing
    /// deeper. A folder inside a share is just a folder; the share itself is a volume.
    /// </summary>
    private static bool IsShareRoot(string? path)
    {
        if (path is null || !path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = path.TrimEnd('\\', '/').Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 2;
    }

    /// <summary>
    /// What the cursor is pointing at, for the preview: what to load, how to load it, and - for a
    /// deleted file - where it came from.
    /// </summary>
    private readonly record struct CursorTarget(string? Path, string? OriginalPath, PreviewTarget Kind);

    /// <summary>
    /// Loads the current preview again as the next attempt, when the last one timed out and
    /// attempts remain. A new generation, like any other load, so a late result from the attempt
    /// that timed out is discarded rather than mistaken for this one.
    /// </summary>
    /// <remarks>
    /// Only while the cursor is still on the file that timed out: a retry is an answer to what is
    /// on screen, and anything else would load a preview for a file nobody is looking at.
    /// </remarks>
    private static (AppState, IReadOnlyList<Effect>) RetryPreview(AppState state, PaneId paneId)
    {
        if (state.PaneOf(paneId) is not { } pane)
        {
            return (state, NoEffects);
        }

        var preview = pane.Preview;
        if (!preview.CanRetry || preview.Path is null)
        {
            return (state, NoEffects);
        }

        var target = ResolveCursorFileTarget(pane);
        if (!string.Equals(target.Path, preview.Path, StringComparison.Ordinal))
        {
            return (state, NoEffects);
        }

        var generation = preview.Generation + 1;
        var attempt = preview.Attempt + 1;
        var loading = state.WithPane(pane with
        {
            Preview = new PreviewState(generation, preview.Path, PreviewKind.Loading, Text: null, ImageBytes: [], Error: null)
            {
                OriginalPath = preview.OriginalPath,
                Attempt = attempt,
            },
        });

        return (loading, [new Effect.LoadPreview(pane.Id, generation, preview.Path, target.Kind, attempt)]);
    }

    private static AppState PreviewLoaded(
        AppState state,
        PaneId paneId,
        int generation,
        PreviewKind kind,
        string? text,
        ImmutableArray<byte> imageBytes,
        string? binaryLabel,
        PreviewMetadata? metadata,
        bool timedOut)
    {
        if (state.PaneOf(paneId) is not { } pane || generation != pane.Preview.Generation)
        {
            return state;
        }

        // Binary results have no body to show, so the label doubles as PreviewState.Text - see its
        // remarks.
        var displayText = kind == PreviewKind.Binary ? binaryLabel : text;
        return state.WithPane(pane with
        {
            Preview = pane.Preview with
            {
                Kind = kind,
                Text = displayText,
                ImageBytes = imageBytes,
                Error = null,
                Metadata = metadata,
                TimedOut = timedOut,
            },
        });
    }

    private static AppState PreviewCapacityLoaded(AppState state, PaneId paneId, int generation, PreviewCapacity capacity)
    {
        if (state.PaneOf(paneId) is not { } pane || generation != pane.Preview.Generation)
        {
            return state;
        }

        return state.WithPane(pane with
        {
            Preview = pane.Preview with
            {
                Kind = PreviewKind.Capacity,
                Text = null,
                ImageBytes = [],
                Error = null,
                Metadata = null,
                Capacity = capacity,
            },
        });
    }

    private static AppState PreviewFailed(AppState state, PaneId paneId, int generation, string error)
    {
        if (state.PaneOf(paneId) is not { } pane || generation != pane.Preview.Generation)
        {
            return state;
        }

        return state.WithPane(pane with { Preview = pane.Preview with { Kind = PreviewKind.None, Error = error } });
    }
}
