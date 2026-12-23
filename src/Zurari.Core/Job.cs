using System.Collections.Immutable;

namespace Zurari.Core;

/// <summary>What kind of file transfer a <see cref="Job"/> performs.</summary>
public enum JobKind
{
    /// <summary>Sources are copied into the destination; originals are left in place.</summary>
    Copy,

    /// <summary>Sources are moved into the destination; originals are removed.</summary>
    Move,
}

/// <summary>Lifecycle state of a <see cref="Job"/>.</summary>
public enum JobStatus
{
    /// <summary>Submitted to the engine but not yet picked up by the worker.</summary>
    Queued,

    /// <summary>The worker is actively transferring files for this job.</summary>
    Running,

    /// <summary>Finished successfully (possibly with some files skipped due to conflicts).</summary>
    Completed,

    /// <summary>Finished because of an unexpected error; see <see cref="Job.Error"/>.</summary>
    Failed,

    /// <summary>Finished because <see cref="Msg.JobCancelRequested"/> was honored.</summary>
    Cancelled,

    /// <summary>
    /// The engine found a same-named entry already at the destination and is blocked waiting for
    /// the user's answer about it (see <see cref="Msg.JobConflictAsked"/>); resumes as
    /// <see cref="Running"/> once <see cref="Msg.JobConflictResolved"/> arrives.
    /// </summary>
    WaitingConflict,
}

/// <summary>
/// The user's answer about one same-named item - see <see cref="Msg.JobConflictAsked"/> /
/// <see cref="Msg.JobConflictResolved"/>. Asked one item at a time, as in rwf; an answer can also be
/// given for every item still to come (<see cref="Msg.JobConflictResolved.ToRest"/>).
/// </summary>
public enum ConflictDecision
{
    /// <summary>Replace the destination's entry with the source's.</summary>
    Overwrite,

    /// <summary>Leave the destination's entry alone and do not transfer this one.</summary>
    Skip,

    /// <summary>Abort the job entirely without transferring anything further.</summary>
    Cancel,

    /// <summary>Overwrite when the source is newer than the destination's entry, otherwise skip (rwf's Overwrite if New).</summary>
    OverwriteIfNewer,

    /// <summary>Transfer this one under <see cref="Msg.JobConflictResolved.NewName"/>, beside the existing entry.</summary>
    Rename,
}

/// <summary>
/// One same-named item a job is asking about: both sides, so the answer can rest on dates and sizes.
/// </summary>
/// <param name="Index">Which same-named item this is, from 1.</param>
/// <param name="Total">How many same-named items the job found.</param>
/// <param name="Name">The item's path within the job (<c>memo.txt</c>, <c>sub\memo.txt</c>).</param>
/// <param name="SourcePath">The source's full path.</param>
/// <param name="SourceModified">The source's last-write time (local).</param>
/// <param name="SourceSize">The source's size in bytes (0 for a folder).</param>
/// <param name="DestPath">The existing destination entry's full path.</param>
/// <param name="DestModified">The destination entry's last-write time (local).</param>
/// <param name="DestSize">The destination entry's size in bytes (0 for a folder).</param>
/// <param name="IsDirectory">The item is a folder (a whole folder moved on one volume).</param>
/// <param name="RenameError">
/// Set when this is asked again because the name typed for 改名 could not be used - why.
/// </param>
/// <param name="AttemptedName">The name that was refused, with <paramref name="RenameError"/>.</param>
public sealed record ConflictItem(
    int Index,
    int Total,
    string Name,
    string SourcePath,
    DateTime SourceModified,
    long SourceSize,
    string DestPath,
    DateTime DestModified,
    long DestSize,
    bool IsDirectory = false,
    string? RenameError = null,
    string? AttemptedName = null);

/// <summary>The 改名 box of the same-name dialog: the job it answers and the name typed so far.</summary>
public sealed record ConflictRenameState(int JobId, string Text);

/// <summary>
/// A background copy/move operation and its live progress, as tracked in <see cref="AppState.Jobs"/>.
/// Contains no I/O types (BannedSymbols enforces this) - everything the Runtime learns while
/// executing the job is reduced to this shape via <see cref="Msg.JobProgress"/> and friends.
/// </summary>
/// <param name="JobId">Stable identifier, unique within a single <see cref="AppState"/>.</param>
/// <param name="Kind">Whether this job copies or moves its sources.</param>
/// <param name="Sources">Full paths of the top-level files/directories being transferred.</param>
/// <param name="DestDir">Full path of the directory the sources are transferred into.</param>
/// <param name="Status">Current lifecycle state.</param>
/// <param name="DoneFiles">Number of files fully processed so far (including skipped ones).</param>
/// <param name="TotalFiles">Total number of files the pre-scan found, or 0 before the first progress report.</param>
/// <param name="DoneBytes">Bytes transferred so far (skipped files count their full size as done).</param>
/// <param name="TotalBytes">Total bytes the pre-scan found, or 0 before the first progress report.</param>
/// <param name="CurrentFile">Name of the file currently being transferred, or <c>null</c> when idle/finished.</param>
/// <param name="Error">Set only when <see cref="Status"/> is <see cref="JobStatus.Failed"/>.</param>
/// <param name="SkippedFiles">Number of files skipped because a same-named entry already existed at the destination.</param>
/// <param name="Conflict">
/// The same-named item being asked about, set by <see cref="Msg.JobConflictAsked"/> while
/// <see cref="Status"/> is <see cref="JobStatus.WaitingConflict"/>.
/// </param>
public sealed record Job(
    int JobId,
    JobKind Kind,
    ImmutableArray<string> Sources,
    string DestDir,
    JobStatus Status = JobStatus.Queued,
    int DoneFiles = 0,
    int TotalFiles = 0,
    long DoneBytes = 0,
    long TotalBytes = 0,
    string? CurrentFile = null,
    string? Error = null,
    int SkippedFiles = 0,
    ConflictItem? Conflict = null)
{
    /// <summary>The undo or redo this job runs (7e), or <c>null</c> for a copy or a move.</summary>
    public ReversalPlan? Reversal { get; init; }
}
