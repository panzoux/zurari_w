using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>
/// A description of I/O the Runtime must perform on behalf of Core (read a
/// directory, copy files, load a preview...). Core never performs I/O itself;
/// it returns effects from <see cref="Transition.Apply"/> and later receives
/// the outcome as a <see cref="Msg"/>.
/// </summary>
public abstract record Effect
{
    private protected Effect()
    {
    }

    /// <summary>
    /// Enumerate <paramref name="Location"/> and report it back as
    /// <see cref="Msg.DirectoryLoaded"/> or <see cref="Msg.DirectoryLoadFailed"/> for
    /// <paramref name="At"/>. How it is enumerated is the Runtime's business: a
    /// <see cref="Zurari.Core.Location.RealDirectory"/> is a filesystem listing, while
    /// <see cref="Zurari.Core.Location.Drives"/> is synthesized from the machine's drives.
    /// </summary>
    /// <param name="At">Which column the result belongs to.</param>
    /// <param name="Location">What to enumerate.</param>
    /// <param name="Speculative">
    /// Whether this read is only to show what the cursor is resting on, rather than somewhere the
    /// user has actually gone. True for the auto-extended column to the right of the focus, which is
    /// re-requested on every cursor move - so the App holds the newest for a moment before sending
    /// it, the way it already does for previews, instead of putting a directory read on the worker
    /// pool for every keystroke of a held-down arrow.
    /// </param>
    public sealed record ReadDirectory(
        ColumnRef At, Location Location, bool Speculative = false) : Effect;

    /// <summary>
    /// Move every path in <paramref name="Targets"/> to the recycle bin as a single batch
    /// operation - or, when <paramref name="Permanent"/> is <c>true</c>, delete them outright,
    /// bypassing the recycle bin (Shift+Delete). Reports the outcome back as
    /// <see cref="Msg.ShellOpCompleted"/> or <see cref="Msg.ShellOpFailed"/> for
    /// <paramref name="At"/>/<paramref name="ColumnLocation"/> (the containing column, so a
    /// successful delete can trigger a re-read of that column).
    /// </summary>
    public sealed record DeleteToRecycleBin(
        ColumnRef At, Location ColumnLocation, ImmutableArray<string> Targets, bool Permanent = false) : Effect;

    /// <summary>
    /// Copy or move <paramref name="Paths"/> into <paramref name="DestPath"/> via the shell's
    /// <c>IFileOperation</c>, which owns its own progress/overwrite UI. <paramref name="DestPath"/>
    /// may be a subdirectory row within the column rather than the column's own path (a
    /// row-granular drop), so the outcome is reported back against <paramref name="ColumnLocation"/> -
    /// the location shown by <paramref name="At"/> at the time the drop was issued - as
    /// <see cref="Msg.ShellOpCompleted"/> or <see cref="Msg.ShellOpFailed"/>, matching the
    /// staleness contract every other column-keyed result follows (ignored unless the column still
    /// shows that location) and triggering a re-read of the column, not the row that was dropped onto.
    /// </summary>
    public sealed record ShellCopyOrMove(
        ColumnRef At, Location ColumnLocation, string DestPath, ImmutableArray<string> Paths, bool IsMove) : Effect;

    /// <summary>
    /// Runs the internal job engine's copy or move of <paramref name="Sources"/> into
    /// <paramref name="DestDir"/> for <paramref name="JobId"/>. Reports progress via
    /// <see cref="Msg.JobProgress"/> and finishes with <see cref="Msg.JobCompleted"/>,
    /// <see cref="Msg.JobFailed"/>, or <see cref="Msg.JobCancelled"/>.
    /// </summary>
    public sealed record RunFileJob(
        int JobId, JobKind Kind, ImmutableArray<string> Sources, string DestDir) : Effect;

    /// <summary>
    /// Requests cooperative cancellation of the job engine's <paramref name="JobId"/>, whether it
    /// is still queued or already running. The engine confirms via <see cref="Msg.JobCancelled"/>;
    /// this effect itself never produces a Msg.
    /// </summary>
    public sealed record CancelJob(int JobId) : Effect;

    /// <summary>
    /// Wakes the job engine worker blocked waiting on <paramref name="JobId"/>'s same-name question
    /// (see <see cref="Msg.JobConflictAsked"/>) with the user's <paramref name="Decision"/>, for this
    /// item or (<paramref name="ToRest"/>) every one still to come; <paramref name="NewName"/> for a rename.
    /// Handled synchronously by the engine, the same way as <see cref="CancelJob"/> - it never
    /// itself produces a Msg; the job's own progress/completion Msgs resume once the worker wakes.
    /// </summary>
    public sealed record ResolveJobConflict(
        int JobId, ConflictDecision Decision, bool ToRest = false, string? NewName = null) : Effect;

    /// <summary>
    /// Loads a preview of whatever <paramref name="Target"/> says <paramref name="Path"/> is. For a
    /// file: image bytes (whole file, capped),
    /// decoded text (head only), or a <see cref="FileTypeDetector"/> label for anything else.
    /// Reports back as <see cref="Msg.PreviewLoaded"/> or <see cref="Msg.PreviewFailed"/>, both
    /// carrying <paramref name="Pane"/> and <paramref name="Generation"/> unchanged so a superseded
    /// request's result can be told apart from the current one and discarded. Ignored unless
    /// <paramref name="Pane"/> still exists and <paramref name="Generation"/> matches that pane's
    /// <see cref="Pane.Preview"/> generation.
    /// </summary>
    /// <param name="Attempt">Which attempt at this file, from 1; later attempts may wait longer.</param>
    public sealed record LoadPreview(
        PaneId Pane, int Generation, string Path, PreviewTarget Target = PreviewTarget.File, int Attempt = 1) : Effect;

    /// <summary>
    /// Abandons the in-flight <see cref="LoadPreview"/> for <paramref name="Pane"/>'s
    /// <paramref name="Generation"/>: the cursor has moved off that file, so its result is already
    /// destined to be discarded by the generation check.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Discarding the result was never the expensive part. A preview can be arbitrarily slow -
    /// opening a handle on a cloud placeholder hydrates it, and a video thumbnail shells out to
    /// ffmpeg for up to thirty seconds - and without this the work ran to completion regardless,
    /// holding a worker the whole time. Fast cursor movement through a directory of videos could
    /// therefore queue up minutes of work whose results were all thrown away.
    /// </para>
    /// <para>
    /// Like <see cref="CancelJob"/>, this produces no <see cref="Msg"/> of its own: the abandoned
    /// load simply stops, and the request that superseded it reports normally.
    /// </para>
    /// </remarks>
    public sealed record CancelPreview(PaneId Pane, int Generation) : Effect;

    /// <summary>
    /// Adds <paramref name="Path"/> to the drive pane's pinned places, or removes it when
    /// <paramref name="Pin"/> is <c>false</c>. Persisted, so it survives a restart.
    /// </summary>
    /// <remarks>
    /// Reports back as <see cref="Msg.PlacesChanged"/> whether or not anything actually changed -
    /// pinning something already pinned is a no-op the user should still see settle.
    /// </remarks>
    public sealed record SetPinned(string Path, bool Pin) : Effect;

    /// <summary>
    /// Mounts the disc image at <paramref name="Path"/> as a drive, through the shell's own
    /// <c>mount</c> verb - the same thing double-clicking it in Explorer does.
    /// </summary>
    /// <remarks>
    /// Reports back as <see cref="Msg.ImageMounted"/> with the drive that appeared, or
    /// <see cref="Msg.NoticeRaised"/> if it did not. ISO only: <c>Windows.IsoFile</c> registers the
    /// verb and needs no elevation, while VHD/VHDX go through <c>AttachVirtualDisk</c>, which does.
    /// Unmounting is the shell context menu's 取り出し, which needs nothing from us.
    /// </remarks>
    public sealed record MountImage(string Path) : Effect;

    /// <summary>
    /// Opens <paramref name="Path"/> with whatever Windows opens it with - the double-click.
    /// </summary>
    /// <remarks>
    /// The shell's own UI is deliberately left on for this one, unlike every other verb this app
    /// invokes: a file with no association is supposed to raise "how do you want to open this?", and
    /// suppressing that would turn a normal prompt into a keypress that did nothing.
    /// </remarks>
    public sealed record OpenWithDefaultApp(string Path) : Effect;

    /// <summary>
    /// Hands <paramref name="Paths"/> to kbddnd, which lets the user pick a window from the keyboard
    /// and drops them on it. Fire and forget: how it ended comes back, if at all, as
    /// <see cref="Msg.NoticeRaised"/>.
    /// </summary>
    public sealed record SendToWindow(ImmutableArray<string> Paths) : Effect;

    /// <summary>
    /// Renames one entry, reporting back as <see cref="Msg.RenameCompleted"/> or
    /// <see cref="Msg.RenameFailed"/>.
    /// </summary>
    public sealed record RenameEntry(ColumnRef At, Location Location, string OldName, string NewName) : Effect;

    /// <summary>
    /// Creates a new folder in <paramref name="Location"/>, reporting the name it ended up with.
    /// </summary>
    /// <remarks>
    /// The name is the Runtime's to decide, because deciding it means looking at what is already
    /// there: "新しいフォルダー" may be taken, and finding that out is a directory read.
    /// </remarks>
    public sealed record CreateFolder(ColumnRef At, Location Location) : Effect;

    /// <summary>
    /// Remembers every pane's view options, top first, so each position comes back the way it was
    /// left. Sent whole, like <see cref="SetCollapsedGroups"/>, so the last one written is the whole
    /// truth; that relies on the Runtime writing settings effects in submission order (one serial
    /// writer). Also records whether the split is open: more than one view means it is.
    /// </summary>
    public sealed record SetPaneViews(ImmutableArray<ViewOptions> TopFirst) : Effect;

    /// <summary>Remembers whether the preview is hidden, for the next launch.</summary>
    public sealed record SetPreviewHidden(bool Hidden) : Effect;

    /// <summary>Remembers whether the tab bar is hidden, for the next launch.</summary>
    public sealed record SetTabBarHidden(bool Hidden) : Effect;

    /// <summary>
    /// Writes <paramref name="Session"/> as the one to bring back at the next launch (7f.6). Sent by
    /// the App on a timer and on closing, not by Core. Written in submission order, like the settings.
    /// </summary>
    public sealed record SaveSession(SessionSnapshot Session) : Effect;

    /// <summary>
    /// Remembers which sections of the drive pane are collapsed, so they come back that way.
    /// </summary>
    /// <remarks>
    /// Carries the whole set rather than the one section that just changed: the set is what gets
    /// written, and sending it whole means the last one written is the whole truth - provided the
    /// Runtime writes settings effects in submission order, which its serial writer does. Reports nothing back - the collapse has already been
    /// applied to the state that emitted this, so there is nothing to wait for.
    /// </remarks>
    public sealed record SetCollapsedGroups(ImmutableArray<string> Groups) : Effect;

    /// <summary>
    /// Expands <paramref name="Word"/> with migemo - romaji to the kana and kanji it may stand for -
    /// and reports the compiled pattern back as <see cref="Msg.MigemoExpanded"/>. Compiled there, not
    /// here: the pattern for a single letter runs to tens of kilobytes.
    /// </summary>
    public sealed record ExpandMigemo(string Word) : Effect;

    /// <summary>
    /// Finds out where <paramref name="Path"/> - typed in the address bar or picked from a list -
    /// really is: quotes trimmed, <c>%VARS%</c> expanded, relative to <paramref name="BaseDirectory"/>,
    /// every segment in its real letter case. A folder reports <see cref="Msg.JumpResolved"/>; a file
    /// reports its folder with the file as the name to reveal; anything else
    /// <see cref="Msg.JumpFailed"/> carrying <paramref name="Path"/> as given. <paramref name="Reveal"/>
    /// names the entry to put the cursor on when <paramref name="Path"/> is a folder; the folder is
    /// then not selected.
    /// </summary>
    public sealed record ResolveJump(
        PaneId Pane, string Path, string? BaseDirectory, bool Select = false, string? Reveal = null) : Effect;

    /// <summary>
    /// Append <paramref name="Report"/> to the operation log file (7d), one line per row. Best effort:
    /// a log that cannot be written is given up on silently, and produces no Msg.
    /// </summary>
    public sealed record AppendOperationLog(OperationReport Report) : Effect;

    /// <summary>
    /// Look at the disk as it is now and say which rows of <paramref name="Plan"/> cannot be put back
    /// (7e). Changes nothing. Answers with <see cref="Msg.ReversalsChecked"/>.
    /// </summary>
    public sealed record CheckReversals(ReversalPlan Plan) : Effect;

    /// <summary>
    /// Run an undo or a redo (7e) as job <see cref="ReversalPlan.JobId"/>: never overwrites; each row
    /// succeeds or fails by itself. Sends <see cref="Msg.JobProgress"/>, then
    /// <see cref="Msg.OperationFinished"/> with the plan, then <see cref="Msg.JobCompleted"/> or
    /// <see cref="Msg.JobCancelled"/>.
    /// </summary>
    public sealed record RunReversals(ReversalPlan Plan) : Effect;

    /// <summary><see cref="CancelJob"/> for a plan that Shell runs (<see cref="ReversalPlan.Recycles"/>).</summary>
    public sealed record CancelRecycle(int JobId) : Effect;
}
