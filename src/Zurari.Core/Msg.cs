using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>
/// Everything that can happen, expressed as data: user input translated by the
/// App layer, and results/progress/errors coming back from the Runtime workers.
/// </summary>
public abstract record Msg
{
    private Msg()
    {
    }

    /// <summary>Does nothing. Exists so the transition harness is testable from day zero.</summary>
    public sealed record Noop : Msg;

    /// <summary>Move the cursor of <paramref name="At"/> up by one entry.</summary>
    public sealed record CursorUp(ColumnRef At) : Msg;

    /// <summary>Move the cursor of <paramref name="At"/> down by one entry.</summary>
    public sealed record CursorDown(ColumnRef At) : Msg;

    /// <summary>Move the cursor of <paramref name="At"/> up by <paramref name="PageSize"/> entries.</summary>
    public sealed record CursorPageUp(ColumnRef At, int PageSize) : Msg;

    /// <summary>Move the cursor of <paramref name="At"/> down by <paramref name="PageSize"/> entries.</summary>
    public sealed record CursorPageDown(ColumnRef At, int PageSize) : Msg;

    /// <summary>Move the cursor of <paramref name="At"/> to its first entry.</summary>
    public sealed record CursorHome(ColumnRef At) : Msg;

    /// <summary>Move the cursor of <paramref name="At"/> to its last entry.</summary>
    public sealed record CursorEnd(ColumnRef At) : Msg;

    /// <summary>
    /// Move the cursor of <paramref name="At"/> directly to <paramref name="EntryIndex"/>
    /// (clamped into range). Used for pointer clicks, which pick an absolute row rather than a delta.
    /// </summary>
    public sealed record CursorTo(ColumnRef At, int EntryIndex) : Msg;

    /// <summary>Give keyboard focus to <paramref name="At"/>.</summary>
    public sealed record FocusColumn(ColumnRef At) : Msg;

    /// <summary>
    /// Activate the entry at <paramref name="EntryIndex"/> in <paramref name="At"/>. For a
    /// directory or drive, extends the browser one column to the right and requests its listing;
    /// <paramref name="FocusChild"/> (default <c>true</c>) decides whether keyboard focus follows
    /// into that new child column (Enter / → / double-click) or stays on <paramref name="At"/>
    /// itself (a plain click on the directory - the child pane still opens, but the strong
    /// cursor-row highlight and title-bar path stay put). For a file, selects it and moves focus to
    /// <paramref name="At"/> regardless of <paramref name="FocusChild"/> - there is no
    /// child column to focus - and opens it unless <paramref name="OpenFile"/> is <c>false</c>
    /// (a single click only selects a file; Enter and double-click open it).
    /// </summary>
    public sealed record EnterDirectory(ColumnRef At, int EntryIndex, bool FocusChild = true, bool OpenFile = true) : Msg;

    /// <summary>Move focus from <paramref name="At"/> to the column to its left, Finder style.</summary>
    public sealed record GoToParent(ColumnRef At) : Msg;

    /// <summary>Re-request the listing of every column, keeping current entries visible while loading.</summary>
    public sealed record Refresh : Msg;

    /// <summary>
    /// A <c>ReadDirectory</c> effect succeeded. Race-safe: ignored unless
    /// <paramref name="At"/> is still in range and that column's location still equals
    /// <paramref name="Location"/> (otherwise it is a stale result from a superseded read).
    /// Ignored when <c>At.Pane</c> no longer exists (the pane was closed).
    /// </summary>
    public sealed record DirectoryLoaded(ColumnRef At, Location Location, ImmutableArray<Entry> Entries) : Msg;

    /// <summary>
    /// A <c>ReadDirectory</c> effect failed. Subject to the same staleness check as
    /// <see cref="DirectoryLoaded"/>.
    /// </summary>
    public sealed record DirectoryLoadFailed(ColumnRef At, Location Location, string Error) : Msg;

    /// <summary>
    /// Delete the entry at <paramref name="EntryIndex"/> in <paramref name="At"/> to the
    /// recycle bin, or - when <paramref name="Permanent"/> is <c>true</c> (Shift+Delete) - bypassing
    /// it entirely. Drive entries are ignored (there is nothing to delete). Marks the column
    /// <see cref="LoadState.Loading"/> (keeping its entries visible) and emits
    /// <see cref="Effect.DeleteToRecycleBin"/>.
    /// </summary>
    public sealed record DeleteEntry(ColumnRef At, int EntryIndex, bool Permanent = false) : Msg;

    /// <summary>
    /// Drop <paramref name="Paths"/> onto <paramref name="At"/>, to be copied or moved
    /// there. When <paramref name="TargetEntryIndex"/> names a Directory or Drive row in that
    /// column, the destination is that entry's child path; otherwise (background drop, or a row
    /// that is not a container) the destination is the column's own path. Ignored if the column is
    /// out of range, the resolved destination is empty (dropping onto the virtual root's
    /// background), or <paramref name="Paths"/> is empty. Sources that would be no-ops relative to
    /// the destination (already there, the destination itself, or an ancestor of the destination)
    /// are silently filtered out; if nothing remains, the drop is a complete no-op (no effect, no
    /// error). <paramref name="ShiftHeld"/> forces a move, <paramref name="CtrlHeld"/> forces a
    /// copy (Shift wins if both are held); otherwise the transfer moves when source and destination
    /// share a volume root and copies otherwise (Explorer's default). Marks the column
    /// <see cref="LoadState.Loading"/> (keeping its entries visible) and emits
    /// <see cref="Effect.ShellCopyOrMove"/>.
    /// </summary>
    public sealed record DropFiles(
        ColumnRef At, int TargetEntryIndex, ImmutableArray<string> Paths, bool ShiftHeld, bool CtrlHeld) : Msg;

    /// <summary>
    /// A shell operation (<see cref="Effect.DeleteToRecycleBin"/> or
    /// <see cref="Effect.ShellCopyOrMove"/>) succeeded. <paramref name="AffectedDirs"/> lists every
    /// directory whose contents actually changed (e.g. a move's destination and, for a move only,
    /// the distinct parents of its sources; a delete's targets' distinct parents) - computed by the
    /// Shell executor, which has the effect at hand. Re-emits <see cref="Effect.ReadDirectory"/> for
    /// every column in every pane whose path matches one of <paramref name="AffectedDirs"/>, and for
    /// <paramref name="At"/> only if that column still exists and still shows
    /// <paramref name="ColumnLocation"/>. The completing column may be gone (its pane closed, its
    /// chain truncated); the affected folders are re-read regardless, because the disk changed.
    /// Re-read columns stay <see cref="LoadState.Loading"/> until their read completes; columns
    /// showing an unrelated directory are left untouched.
    /// </summary>
    public sealed record ShellOpCompleted(
        ColumnRef At, Location ColumnLocation, ImmutableArray<string> AffectedDirs) : Msg;

    /// <summary>
    /// A shell operation (<see cref="Effect.DeleteToRecycleBin"/> or
    /// <see cref="Effect.ShellCopyOrMove"/>) failed. Ignored unless <paramref name="At"/> still
    /// names a column showing <paramref name="ColumnLocation"/> (nothing changed on disk, so
    /// nothing else needs re-reading).
    /// </summary>
    public sealed record ShellOpFailed(ColumnRef At, Location ColumnLocation, string Error) : Msg;

    /// <summary>
    /// Flip the mark of the entry at <paramref name="EntryIndex"/> in <paramref name="At"/>
    /// and move that column's cursor to it. Out-of-range column or entry index is a no-op. Drive
    /// entries can be marked like any other entry (harmless, since <see cref="DeleteMarked"/>
    /// ignores marked drives).
    /// </summary>
    public sealed record ToggleMark(ColumnRef At, int EntryIndex) : Msg;

    /// <summary>
    /// Flip the mark of the entry currently under <paramref name="At"/>'s cursor, then
    /// advance the cursor by one (clamped to the last entry) - the classic filer Space behavior.
    /// No-op when the column is out of range, empty, or its cursor is -1.
    /// </summary>
    public sealed record ToggleMarkAtCursor(ColumnRef At) : Msg;

    /// <summary>Unmark every entry in <paramref name="At"/>. Out-of-range column is a no-op.</summary>
    public sealed record ClearMarks(ColumnRef At) : Msg;

    /// <summary>
    /// Delete every marked Directory/File entry (marked Drives are ignored) in
    /// <paramref name="At"/> to the recycle bin as a single batch, or - when
    /// <paramref name="Permanent"/> is <c>true</c> (Shift+Delete) - bypassing it entirely. No-op if
    /// the column has no such marked entry (or is out of range) - the App layer is expected to fall
    /// back to <see cref="DeleteEntry"/> for the cursor entry in that case. Marks the column
    /// <see cref="LoadState.Loading"/> (keeping its entries visible) and emits one
    /// <see cref="Effect.DeleteToRecycleBin"/> carrying all marked full paths.
    /// </summary>
    public sealed record DeleteMarked(ColumnRef At, bool Permanent = false) : Msg;

    /// <summary>
    /// Marks every entry in <paramref name="At"/> between <paramref name="FromIndex"/> and
    /// <paramref name="ToIndex"/> (either order; both clamped into the column's entries range), then
    /// moves the cursor to the clamped <paramref name="ToIndex"/>. When <paramref name="Additive"/>
    /// is <c>false</c>, every entry outside the range is unmarked (replaces the selection); when
    /// <c>true</c>, existing marks outside the range are preserved. Used by rubber-band (rectangle)
    /// multi-select. Out-of-range column or an empty column is a no-op.
    /// </summary>
    public sealed record MarkRange(ColumnRef At, int FromIndex, int ToIndex, bool Additive) : Msg;

    /// <summary>
    /// Paste <paramref name="Sources"/> into <paramref name="At"/>'s directory, copying
    /// when <paramref name="IsMove"/> is <c>false</c> or moving when it is <c>true</c>. Ignored if
    /// the column is out of range, its Path is empty (the virtual root has nothing to paste into),
    /// or <paramref name="Sources"/> is empty. Subject to the same no-op filtering as
    /// <see cref="DropFiles"/> (already-there / dest-itself / dest-inside-source sources are
    /// dropped first; if nothing remains, this is a complete no-op). Otherwise appends a new
    /// <see cref="Job"/> (id <see cref="AppState.NextJobId"/>, status Queued) to
    /// <see cref="AppState.Jobs"/>, increments <see cref="AppState.NextJobId"/>, and emits
    /// <see cref="Effect.RunFileJob"/>.
    /// </summary>
    public sealed record PasteRequested(ColumnRef At, ImmutableArray<string> Sources, bool IsMove) : Msg;

    /// <summary>
    /// Progress report for the job engine's <paramref name="JobId"/>: marks it Running and updates
    /// its counters/current file. Ignored (no-op) if no job with that id is tracked in
    /// <see cref="AppState.Jobs"/> - it either finished already or belongs to a state this Msg is
    /// stale against.
    /// </summary>
    public sealed record JobProgress(
        int JobId, int DoneFiles, int TotalFiles, long DoneBytes, long TotalBytes, string? CurrentFile) : Msg;

    /// <summary>
    /// <paramref name="JobId"/> finished successfully. Marks it Completed (DoneFiles = TotalFiles,
    /// CurrentFile cleared, <see cref="Job.SkippedFiles"/> set to <paramref name="SkippedFiles"/>)
    /// and re-requests every column whose Path matches one of <paramref name="AffectedDirs"/> -
    /// same mechanism as <see cref="ShellOpCompleted"/> (marks the column Loading and emits
    /// <see cref="Effect.ReadDirectory"/>). Ignored if no job with that id is tracked.
    /// </summary>
    public sealed record JobCompleted(int JobId, int SkippedFiles, ImmutableArray<string> AffectedDirs) : Msg;

    /// <summary>
    /// <paramref name="JobId"/> failed unexpectedly. Marks it Failed with <paramref name="Error"/>.
    /// Ignored if no job with that id is tracked.
    /// </summary>
    public sealed record JobFailed(int JobId, string Error) : Msg;

    /// <summary>
    /// <paramref name="JobId"/> was cancelled (in response to <see cref="JobCancelRequested"/>).
    /// Marks it Cancelled and, since partial work may have happened, refreshes columns exactly like
    /// <see cref="JobCompleted"/> does via <paramref name="AffectedDirs"/>. Ignored if no job with
    /// that id is tracked.
    /// </summary>
    public sealed record JobCancelled(int JobId, ImmutableArray<string> AffectedDirs) : Msg;

    /// <summary>
    /// Requests cancellation of <paramref name="JobId"/>. Emits <see cref="Effect.CancelJob"/> when
    /// a job with that id is tracked and still Queued or Running; state is otherwise unchanged
    /// (the engine confirms completion of the cancellation via <see cref="JobCancelled"/>). No-op
    /// if the job is unknown or already finished (Completed/Failed/Cancelled).
    /// </summary>
    public sealed record JobCancelRequested(int JobId) : Msg;

    /// <summary>
    /// Removes <paramref name="JobId"/> from <see cref="AppState.Jobs"/>, but only when it has
    /// finished (Completed, Failed, or Cancelled) - used to dismiss a job's row from the UI. No-op
    /// if the job is unknown or still Queued/Running.
    /// </summary>
    public sealed record JobDismissed(int JobId) : Msg;

    /// <summary>
    /// An <see cref="Effect.LoadPreview"/> succeeded. Ignored unless <paramref name="Pane"/> still
    /// exists and <paramref name="Generation"/> matches that pane's <see cref="Pane.Preview"/>
    /// generation (otherwise this is a stale result from a target the cursor has since moved past).
    /// <paramref name="BinaryLabel"/>
    /// is only meaningful when <paramref name="Kind"/> is <see cref="PreviewKind.Binary"/> - see
    /// <see cref="PreviewState.Text"/>'s remarks for why it lands in that same field rather than a
    /// dedicated one. <paramref name="ImageBytes"/> is likewise reused for <see cref="PreviewKind.Binary"/>:
    /// rather than add a dedicated field, it carries the file's head (up to a few KB - the Runtime's
    /// job to cap) so the App layer's hex-dump view (<see cref="HexDump.Format"/>) has bytes to
    /// format; for <see cref="PreviewKind.Image"/> it is the whole file (or a thumbnail standing in
    /// for a video or document, with <paramref name="Text"/> naming that file's type), and for every other kind
    /// it is empty. <paramref name="Metadata"/> carries Finder-style inspector data (size/dates,
    /// plus pixel dimensions/depth for images) gathered alongside the load - present for every
    /// kind, not just images; see <see cref="PreviewState.Metadata"/>.
    /// </summary>
    public sealed record PreviewLoaded(
        PaneId Pane,
        int Generation,
        PreviewKind Kind,
        string? Text,
        ImmutableArray<byte> ImageBytes,
        string? BinaryLabel,
        PreviewMetadata? Metadata = null,
        bool TimedOut = false) : Msg;

    /// <summary>
    /// An <see cref="Effect.LoadPreview"/> failed. Subject to the same staleness check as
    /// <see cref="PreviewLoaded"/>.
    /// </summary>
    public sealed record PreviewFailed(PaneId Pane, int Generation, string Error) : Msg;

    /// <summary>
    /// Tries <paramref name="Pane"/>'s current preview again, waiting longer, when its last attempt
    /// timed out and attempts remain (<see cref="PreviewState.CanRetry"/>). Ignored otherwise.
    /// </summary>
    public sealed record RetryPreview(PaneId Pane) : Msg;

    /// <summary>
    /// An <see cref="Effect.LoadPreview"/> for a volume or the recycle bin succeeded. Subject to the
    /// same staleness check as <see cref="PreviewLoaded"/>.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="PreviewLoaded"/> rather than another nullable field on it: that
    /// record already carries three fields that only apply to some kinds, and a capacity shares none
    /// of them - no bytes, no text, no file metadata.
    /// </remarks>
    public sealed record PreviewCapacityLoaded(PaneId Pane, int Generation, PreviewCapacity Capacity) : Msg;

    /// <summary>
    /// Replaces <see cref="AppState.CutPending"/> with <paramref name="Paths"/> (an empty array
    /// clears it) - the Explorer-style "dim the cut rows" feedback for Ctrl+X. Dispatched by the App
    /// layer alongside its own clipboard write; Ctrl+C dispatches this with an empty array (copying
    /// clears any pending-cut look). Also cleared automatically by <see cref="PasteRequested"/>.
    /// </summary>
    public sealed record SetCutPending(ImmutableArray<string> Paths) : Msg;

    /// <summary>
    /// The job engine found a same-named entry at the destination for <paramref name="JobId"/> and
    /// asks what to do with it (<paramref name="Item"/>, one at a time). A job tracked as
    /// <see cref="JobStatus.Queued"/>, <see cref="JobStatus.Running"/> or already
    /// <see cref="JobStatus.WaitingConflict"/> (the next item) waits with <see cref="Job.Conflict"/>
    /// set; the engine is blocked until <see cref="Msg.JobConflictResolved"/>. An item asked again
    /// because a typed name was refused reopens the 改名 box with that name. Ignored if the job is
    /// unknown or finished.
    /// </summary>
    public sealed record JobConflictAsked(int JobId, ConflictItem Item) : Msg;

    /// <summary>
    /// The user answered the same-name dialog for <paramref name="JobId"/> with
    /// <paramref name="Decision"/> - for this item, or (<paramref name="ToRest"/>) for it and every
    /// one still to come; <paramref name="NewName"/> is the name typed for
    /// <see cref="ConflictDecision.Rename"/>. The job goes back to <see cref="JobStatus.Running"/>
    /// and <see cref="Effect.ResolveJobConflict"/> wakes the blocked worker. Ignored if the job is
    /// unknown or not waiting, and a rename with no name.
    /// </summary>
    public sealed record JobConflictResolved(
        int JobId, ConflictDecision Decision, bool ToRest = false, string? NewName = null) : Msg;

    /// <summary>改名 (R) in the same-name dialog: opens its name box, empty.</summary>
    public sealed record ConflictRenameBegin : Msg;

    /// <summary>The text in the 改名 box changed.</summary>
    public sealed record ConflictRenameTextChanged(string Text) : Msg;

    /// <summary>
    /// The 改名 box closed: Enter (<paramref name="Submit"/>) answers the item with the typed name;
    /// Esc goes back to the same-name dialog's buttons.
    /// </summary>
    public sealed record ConflictRenameEnd(bool Submit) : Msg;

    /// <summary>Alt+T: shows or hides the task panel at the bottom of the window.</summary>
    public sealed record ToggleTaskPanel : Msg;

    /// <summary>Ctrl+Shift+V: shows or hides the preview, in every pane.</summary>
    public sealed record TogglePreview : Msg;

    /// <summary>
    /// A <see cref="Zurari.Runtime.DirectoryWatcher"/> observed a filesystem change under
    /// <paramref name="Path"/> made outside zurari (e.g. a file pasted via Explorer). Marks
    /// <see cref="LoadState.Loading"/> and emits <see cref="Effect.ReadDirectory"/> for every column
    /// whose path matches <paramref name="Path"/> (same normalization as
    /// <see cref="ShellOpCompleted"/>'s <c>AffectedDirs</c> matching); no matching column is a no-op.
    /// Note: our own jobs and shell operations also trigger watcher events for directories they just
    /// touched - harmless, since re-reading an already-fresh column is a no-op in effect, so this is
    /// not special-cased away.
    /// </summary>
    public sealed record ExternalDirectoryChanged(string Path) : Msg;

    /// <summary>
    /// Pin the location <paramref name="At"/> is showing, so it appears in the drive pane's
    /// network section. Ignored for a column with no filesystem path of its own - the drive pane
    /// cannot pin itself.
    /// </summary>
    public sealed record PinFocusedLocation(ColumnRef At) : Msg;

    /// <summary>
    /// Add the folder under <paramref name="At"/>'s cursor to the drive pane, without
    /// having to go into it first. Ignored unless the cursor is on something you can open.
    /// </summary>
    /// <remarks>
    /// The gesture that matters in practice. Reaching the drive pane by dragging is not an option
    /// once a few columns are open - it is off-screen to the left, and there is no drag-scroll -
    /// so adding a place has to work from the keyboard, pointing at a folder rather than standing
    /// in it.
    /// </remarks>
    public sealed record PinEntryAtCursor(ColumnRef At) : Msg;

    /// <summary>
    /// The pinned places changed, so any column showing the drive pane is stale. Re-reads every
    /// <see cref="Zurari.Core.Location.Drives"/> column; no such column is a no-op.
    /// </summary>
    public sealed record PlacesChanged : Msg;

    /// <summary>
    /// Ctrl+W. With one pane, adds a second below it, showing the focused column's location and
    /// with <paramref name="NewPaneView"/> (or, when null, a copy of the focused pane's view). Focus
    /// stays where it was. With two, closes the one that does not have focus.
    /// </summary>
    public sealed record ToggleSplit(ViewOptions? NewPaneView = null) : Msg;

    /// <summary>
    /// Gives <paramref name="Pane"/> keyboard focus. Ignored for a pane that does not exist. Ends
    /// sort mode and any rename, which belong to the pane being left.
    /// </summary>
    public sealed record FocusPane(PaneId Pane) : Msg;

    /// <summary>Shift+O. Exchanges the two panes; focus stays on the same position (top stays top).</summary>
    public sealed record SwapPanes : Msg;

    /// <summary>
    /// <c>o</c>. Makes the focused pane show what the other pane shows - the same columns and focused
    /// column, re-derived under this pane's own view. Loaded listings are reused rather than read
    /// again; a column still loading is read again for this pane, since the pending read answers the
    /// other pane. Marks are not copied: a selection belongs to the pane it was made in.
    /// </summary>
    public sealed record SyncToOtherPane : Msg;

    /// <summary>
    /// <c>c</c> / <c>m</c>. Copies (or moves, when <paramref name="IsMove"/>) the focused column's
    /// marked entries - or, with none marked, the entry under its cursor - into the other pane's
    /// "directory under the cursor": the folder the other cursor is on, else that column's own
    /// location. When the entries are already in that directory, the folder under the cursor of the
    /// next column, which is showing it. With one pane, opens the destination picker (7c) instead. Refused with a notice when that directory is the
    /// drive list, or when it is one of the sources or inside one. Otherwise exactly
    /// <see cref="PasteRequested"/>.
    /// </summary>
    public sealed record CopyToOtherPane(bool IsMove) : Msg;

    /// <summary>
    /// <c>-</c>. Sends the focused column's marked entries - or, with none marked, the entry under its
    /// cursor - to a window the user then picks in kbddnd, as if they had been dragged there.
    /// Refused with a notice where there are no real files (the drive list, the recycle bin).
    /// </summary>
    public sealed record SendToWindow : Msg;

    /// <summary>
    /// Collapse or expand the section headed by <paramref name="EntryIndex"/>, from the mouse rather
    /// than the cursor. Ignored unless that row is a header with a section to toggle.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="ToggleMarkAtCursor"/>, which acts wherever the cursor happens to be:
    /// clicking one section's toggle must not move the cursor out of another.
    /// </remarks>
    public sealed record ToggleSection(ColumnRef At, int EntryIndex) : Msg;

    /// <summary>
    /// The sections that were collapsed when the app last ran, applied to every drive list in every
    /// pane. <paramref name="At"/> is only where the restore was triggered (the first drive list to
    /// finish loading): it is not consulted, so the restore is not lost if that column has since been
    /// replaced. A state with no drive list ignores it.
    /// </summary>
    /// <remarks>
    /// A separate message rather than a field on <see cref="DirectoryLoaded"/>: what is in a listing
    /// and how much of it is showing are different questions, and only the one pane that has sections
    /// has an answer to the second.
    /// </remarks>
    public sealed record CollapsedGroupsRestored(ColumnRef At, ImmutableArray<string> Groups) : Msg;

    /// <summary>
    /// An <see cref="Effect.MountImage"/> succeeded and <paramref name="DriveRoot"/> appeared.
    /// Re-reads the drive pane and puts the cursor on the new drive once its row exists.
    /// </summary>
    public sealed record ImageMounted(string DriveRoot) : Msg;

    /// <summary>
    /// Order every sortable listing by <paramref name="Mode"/>. Asking for the mode already in use
    /// reverses it instead - see <see cref="SortOrder.Select"/>.
    /// </summary>
    public sealed record SetSortMode(SortMode Mode) : Msg;

    /// <summary>Turns "folders above files" on or off, leaving the mode alone.</summary>
    public sealed record ToggleDirectoriesFirst : Msg;

    /// <summary>
    /// Shows or hides the entries Windows marks hidden or system. Costs no read: they are already in
    /// <see cref="Column.AllEntries"/> and only filtered out of the visible list.
    /// </summary>
    public sealed record ToggleHiddenFiles : Msg;

    /// <summary>
    /// Opens <see cref="InputMode.Sort"/>, so the inputs that follow choose sort fields. Ignored
    /// while a rename is being typed: a letter meant for the new name must not re-sort the listing
    /// out from under it.
    /// </summary>
    public sealed record EnterSortMode : Msg;

    /// <summary>Closes <see cref="InputMode.Sort"/>. Nothing else changes.</summary>
    public sealed record ExitSortMode : Msg;

    /// <summary>
    /// Orders every sortable listing by <paramref name="Mode"/>, descending. Unlike
    /// <see cref="SetSortMode"/>, asking again does not flip it back - it is a destination, not a
    /// toggle.
    /// </summary>
    public sealed record SetSortDescending(SortMode Mode) : Msg;

    /// <summary>
    /// The view options the user had when the app last ran, applied to <paramref name="Pane"/> at
    /// startup.
    /// </summary>
    public sealed record ViewRestored(PaneId Pane, ViewOptions View) : Msg;

    /// <summary>
    /// Start renaming the row under the cursor. Ignored where a rename means nothing - a header, a
    /// drive, or anything in the drive pane, which holds places rather than files.
    /// </summary>
    public sealed record RenameRequested(ColumnRef At) : Msg;

    /// <summary>Abandons the rename in progress, changing nothing.</summary>
    public sealed record RenameCancelled : Msg;

    /// <summary>
    /// The user finished typing. Refused names come straight back as an error on
    /// <see cref="AppState.Rename"/> with the editor still open; anything else becomes
    /// <see cref="Effect.RenameEntry"/>.
    /// </summary>
    public sealed record RenameSubmitted(string NewName) : Msg;

    /// <summary>
    /// The rename happened. Closes the editor that asked for it and puts the cursor on the new name.
    /// If another row's editor is open by now, the folder is only read again.
    /// </summary>
    public sealed record RenameCompleted(ColumnRef At, Location Location, string OldName, string NewName) : Msg;

    /// <summary>
    /// The rename was refused - a name already taken, a file in use, a permission. The editor stays
    /// open with the text that needs fixing. If that editor is no longer the open one, the reason
    /// becomes <see cref="AppState.Notice"/>.
    /// </summary>
    public sealed record RenameFailed(ColumnRef At, Location Location, string OldName, string Error) : Msg;

    /// <summary>Make a new folder in the focused column's location.</summary>
    public sealed record CreateFolderRequested(ColumnRef At) : Msg;

    /// <summary>
    /// Make a new folder where the cursor is (Shift+K): inside the folder the cursor is on, or, on a
    /// file or in an empty column, in the column's own folder.
    /// </summary>
    public sealed record CreateFolderAtCursor(ColumnRef At) : Msg;

    /// <summary>
    /// A folder was created. Re-reads the column and puts the cursor on it once its row arrives.
    /// </summary>
    public sealed record FolderCreated(ColumnRef At, Location Location, string Name) : Msg;

    /// <summary>
    /// Something to tell the user in the status bar - see <see cref="AppState.Notice"/>. Replaces
    /// whatever was there.
    /// </summary>
    public sealed record NoticeRaised(string Message) : Msg;

    /// <summary>
    /// A key was pressed while a notice was showing: the notice was a reply to what came before, so
    /// it goes. The window sends it ahead of the key's own message, so a key that raises a new notice
    /// still shows it.
    /// </summary>
    public sealed record DismissNotice : Msg;

    /// <summary>
    /// Opens a <c>/</c> search on the focused column. Ignored while renaming or while a search or
    /// Leap is already open. Closes sort mode.
    /// </summary>
    public sealed record BeginSearch : Msg;

    /// <summary>The search text is now <paramref name="Text"/>.</summary>
    public sealed record SearchTextChanged(string Text) : Msg;

    /// <summary>Moves to the next (<c>+1</c>) or previous (<c>-1</c>) match, wrapping around.</summary>
    public sealed record SearchStep(int Delta) : Msg;

    /// <summary>Switches the search between literal segments and a regular expression (Ctrl+R).</summary>
    public sealed record ToggleSearchRegex : Msg;

    /// <summary>
    /// Closes the search. <paramref name="Restore"/> (Esc) puts the cursor back where it was when the
    /// search opened; otherwise (Enter) it stays on the match.
    /// </summary>
    public sealed record EndSearch(bool Restore) : Msg;

    /// <summary>Opens a Leap (F3) on the focused column. Ignored like <see cref="BeginSearch"/>.</summary>
    public sealed record BeginLeap : Msg;

    /// <summary>The Leap filter for the focused column is now <paramref name="Text"/>.</summary>
    public sealed record LeapTextChanged(string Text) : Msg;

    /// <summary>Walks into the folder under the cursor (→, <c>/</c>). Ignored on anything else.</summary>
    public sealed record LeapStepIn : Msg;

    /// <summary>
    /// Walks back out to the parent (←, Backspace in an empty box), whose filter becomes the one
    /// that led in. Ignored in the column the Leap started in.
    /// </summary>
    public sealed record LeapStepOut : Msg;

    /// <summary>Goes back to the column the Leap started in, with an empty filter (Ctrl+K).</summary>
    public sealed record LeapToRoot : Msg;

    /// <summary>
    /// Closes the Leap and removes its filters. <paramref name="Restore"/> (Esc) goes back to where it
    /// started; otherwise (Enter, F3, → on a file) the cursor stays where the Leap took it.
    /// </summary>
    public sealed record EndLeap(bool Restore) : Msg;

    /// <summary>
    /// The migemo expansion of <paramref name="Word"/> (<see cref="Effect.ExpandMigemo"/>), compiled
    /// with <see cref="NameQuery.PatternOptions"/>, or <c>null</c> when there is none. Applied to
    /// every open search or Leap that still has the word among its segments, and dropped otherwise.
    /// </summary>
    public sealed record MigemoExpanded(string Word, System.Text.RegularExpressions.Regex? Pattern) : Msg;

    /// <summary>
    /// Opens a picker over the drive pane's places (<c>b</c>) or the history (<c>h</c>), aimed at the
    /// focused pane. An empty list is a notice instead. Ignored while renaming, while a search or Leap
    /// is open, or while a picker or the address bar already is. <see cref="PickerKind.Destination"/>
    /// is only opened by <see cref="CopyToOtherPane"/> and is ignored here. <see cref="PickerKind.Tabs"/>
    /// lists every tab, the one on screen highlighted.
    /// </summary>
    public sealed record OpenPicker(PickerKind Kind) : Msg;

    /// <summary>The picker's filter text is now <paramref name="Text"/>; the first visible row is highlighted.</summary>
    public sealed record PickerTextChanged(string Text) : Msg;

    /// <summary>Moves the picker's highlight by <paramref name="Delta"/> rows, stopping at the ends.</summary>
    public sealed record PickerStep(int Delta) : Msg;

    /// <summary>Highlights visible row <paramref name="Index"/> (a click). Ignored out of range.</summary>
    public sealed record PickerSelect(int Index) : Msg;

    /// <summary>
    /// Enter: closes the picker and goes to the highlighted folder (<see cref="Effect.ResolveJump"/>),
    /// or copies / moves there for a destination picker, or switches to the tab in the tab list.
    /// Ignored with nothing highlighted.
    /// </summary>
    public sealed record PickerConfirm : Msg;

    /// <summary>
    /// Delete in the tab list: closes the highlighted tab (as <see cref="CloseTab"/>) and keeps the
    /// list open. Ignored for any other picker or with nothing highlighted.
    /// </summary>
    public sealed record PickerCloseTab : Msg;

    /// <summary>Esc: closes the picker, doing nothing.</summary>
    public sealed record PickerCancel : Msg;

    /// <summary>
    /// Ctrl+L: opens the address bar on the focused column's folder. Ignored like <see cref="OpenPicker"/>.
    /// </summary>
    public sealed record BeginAddress : Msg;

    /// <summary>
    /// A click on <paramref name="Pane"/>'s path: opens the address bar for that pane on the path of
    /// the item under its cursor (<see cref="AddressState.Select"/>). Ignored like <see cref="OpenPicker"/>.
    /// </summary>
    public sealed record BeginPathEdit(PaneId Pane) : Msg;

    /// <summary>The address bar now holds <paramref name="Text"/>.</summary>
    public sealed record AddressTextChanged(string Text) : Msg;

    /// <summary>
    /// Closes the address bar. <paramref name="Submit"/> (Enter) goes to what was typed, unless it is
    /// blank; otherwise (Esc, a click elsewhere) nothing happens.
    /// </summary>
    public sealed record EndAddress(bool Submit) : Msg;

    /// <summary>
    /// A <see cref="Effect.ResolveJump"/> found <paramref name="Directory"/> (full path, real case).
    /// <paramref name="Pane"/> shows the whole chain to it - drive list, root, each folder down -
    /// and focuses it, with the cursor on <paramref name="RevealName"/> when there is one. A jump the
    /// pane was owed is done with. Ignored for a pane that is not on screen.
    /// </summary>
    public sealed record JumpResolved(PaneId Pane, string Directory, string? RevealName, bool Select = false) : Msg;

    /// <summary>
    /// A <see cref="Effect.ResolveJump"/> for <paramref name="Path"/> (as asked) found nothing. A
    /// notice, and <paramref name="Path"/> leaves the history if it was there (zrr). A jump
    /// <paramref name="Pane"/> was owed to that very path is given up. Ignored for a pane not on screen.
    /// </summary>
    public sealed record JumpFailed(PaneId Pane, string Path, string Error) : Msg;

    /// <summary>
    /// An operation ended (7d): one row per top-level item, stamped <paramref name="FinishedAt"/> by
    /// whoever performed it. Becomes the newest of <see cref="AppState.Reports"/> and is appended to
    /// the operation log. Sent before the operation's own completion message. No rows, no report.
    /// An undo or a redo (7e) also names its <paramref name="Plan"/>, one row per item of it.
    /// </summary>
    public sealed record OperationFinished(
        OperationKind Kind, DateTime FinishedAt, ImmutableArray<OperationRecord> Records, ReversalPlan? Plan = null) : Msg;

    /// <summary>Shift+L: the report window on the newest report; a notice when there is none.</summary>
    public sealed record OpenReports : Msg;

    /// <summary>Moves the report window's row cursor by <paramref name="Delta"/>, clamped.</summary>
    public sealed record ReportStep(int Delta) : Msg;

    /// <summary>
    /// Shows an older (<paramref name="Delta"/> &gt; 0) or newer report, clamped; its first row is
    /// highlighted.
    /// </summary>
    public sealed record ReportSwitch(int Delta) : Msg;

    /// <summary>Highlights row <paramref name="Index"/> of the shown report (a click). Out of range: no-op.</summary>
    public sealed record ReportSelect(int Index) : Msg;

    /// <summary>
    /// Enter in the report window: closes it and jumps to the highlighted row's destination (its
    /// source when there is none) with the item under the cursor.
    /// </summary>
    public sealed record ReportConfirm : Msg;

    /// <summary>
    /// ↑↓ in the report window: moves within the focused column - between reports on the left (the
    /// rows follow, from their first), between rows on the right. Clamped.
    /// </summary>
    public sealed record ReportMove(int Delta) : Msg;

    /// <summary>← (<paramref name="Reports"/>) or → in the report window: which column has the keys.</summary>
    public sealed record ReportFocus(bool Reports) : Msg;

    /// <summary>Space in the report window: ticks or unticks the highlighted row, if it can be undone.</summary>
    public sealed record ReportToggleTick : Msg;

    /// <summary><c>a</c> in the report window: ticks every row that can be undone, or clears them.</summary>
    public sealed record ReportTickAll : Msg;

    /// <summary>
    /// <c>u</c> in the report window: undoes the ticked rows (or the highlighted one) - or, on an
    /// undo's own report, does them again. Checked first; see <see cref="ReversalsChecked"/>.
    /// </summary>
    public sealed record ReportUndo : Msg;

    /// <summary>
    /// The answer to <see cref="Effect.CheckReversals"/>: the rows that cannot be put back as the disk
    /// is now. None: it starts at once; otherwise the window asks.
    /// </summary>
    public sealed record ReversalsChecked(int JobId, ImmutableArray<ReversalBlock> Blocked) : Msg;

    /// <summary>続行 (<paramref name="Go"/>) or 中止, when some rows cannot be put back.</summary>
    public sealed record ReversalAnswered(bool Go) : Msg;

    /// <summary>Esc: closes the report window.</summary>
    public sealed record CloseReports : Msg;

    /// <summary>
    /// Opens a copy of the current tab - same panes and columns, without marks, search or Leap -
    /// right of it, and switches to it. A notice at <see cref="AppState.MaxTabs"/>.
    /// </summary>
    public sealed record NewTab : Msg;

    /// <summary>
    /// Replaces the open tabs with <paramref name="Session"/>'s, at startup (7f.6). Only the tab that
    /// was on screen reads and jumps; the others do when first activated. A session with no tabs is
    /// ignored.
    /// </summary>
    public sealed record RestoreSession(SessionSnapshot Session) : Msg;

    /// <summary>
    /// Closes tab <paramref name="Id"/>, or the current one when <c>null</c>; closing the current one
    /// shows its right neighbour, else the left one. The last tab is not closed (a notice). Unknown
    /// id: ignored.
    /// </summary>
    public sealed record CloseTab(TabId? Id = null) : Msg;

    /// <summary>Switches to tab <paramref name="Id"/>. Unknown or already current: ignored.</summary>
    public sealed record ActivateTab(TabId Id) : Msg;

    /// <summary>Switches <paramref name="Delta"/> tabs to the right (negative: left), wrapping around.</summary>
    public sealed record CycleTab(int Delta) : Msg;

    /// <summary>Switches to the tab at <paramref name="Index"/> in the bar; -1 is the last. Out of range: ignored.</summary>
    public sealed record ActivateTabAt(int Index) : Msg;

    /// <summary>Moves tab <paramref name="Id"/> to <paramref name="ToIndex"/> in the bar, clamped.</summary>
    public sealed record MoveTab(TabId Id, int ToIndex) : Msg;

    /// <summary>Shows or hides the tab bar.</summary>
    public sealed record ToggleTabBar : Msg;
}
