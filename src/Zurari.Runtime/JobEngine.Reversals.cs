using System.Collections.Immutable;
using Zurari.Core;

namespace Zurari.Runtime;

/// <summary>
/// Undo and redo in the job engine (7e): moving back, copying again, making a folder again. Rows are
/// independent - one that fails does not stop the others - and nothing is ever overwritten. Sending to
/// the recycle bin is Shell's.
/// </summary>
public sealed partial class JobEngine
{
    private void ExecuteReversals(ReversalPlan plan)
    {
        _jobCancellations.TryGetValue(plan.JobId, out var jobCts);
        jobCts ??= new CancellationTokenSource();
        var token = jobCts.Token;
        var records = ImmutableArray.CreateBuilder<OperationRecord>(plan.Items.Length);
        var started = 0;
        var cancelled = false;
        try
        {
            var transfers = new Transfer?[plan.Items.Length];
            var failures = new string?[plan.Items.Length];
            long totalBytes = 0;
            for (var i = 0; i < plan.Items.Length && !token.IsCancellationRequested; i++)
            {
                try
                {
                    transfers[i] = ScanTransfer(plan.Items[i].Action);
                    totalBytes += transfers[i]?.Bytes ?? 0;
                }
                catch (Exception ex) when (IsFileProblem(ex))
                {
                    failures[i] = ex.Message;
                }
            }

            var progress = new JobProgressState(_post, plan.JobId) { TotalFiles = plan.Items.Length, TotalBytes = totalBytes };
            progress.PostInitial();
            for (var i = 0; i < plan.Items.Length; i++)
            {
                var item = plan.Items[i];
                if (cancelled || token.IsCancellationRequested)
                {
                    cancelled = true;
                    records.Add(item.Record with { Outcome = OperationOutcome.Skipped, Reason = "中止したため未処理" });
                    continue;
                }

                started++;
                progress.CurrentFile = Path.GetFileName(item.Record.Source ?? item.Record.Destination);
                progress.MaybePost(force: false);
                string? reason;
                try
                {
                    reason = failures[i] ?? ReversalPreflight.Problem(item.Action, plan);
                    if (reason is null)
                    {
                        reason = Reverse(item.Action, transfers[i], progress, token);
                    }
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    reason = "キャンセル: 途中で中止";
                }
                catch (Exception ex) when (IsFileProblem(ex))
                {
                    reason = ex.Message;
                }

                records.Add(reason is null ? item.Record : item.Record with { Outcome = OperationOutcome.Failed, Reason = reason });
                progress.CompleteFile();
                progress.MaybePost(force: false);
            }

            progress.MaybePost(force: true);
        }
        finally
        {
            if (started > 0)
            {
                _post(new Msg.OperationFinished(plan.Kind, DateTime.Now, records.ToImmutable(), plan));
            }

            var affected = ReversalDirectories(plan);
            _post(cancelled ? new Msg.JobCancelled(plan.JobId, affected) : new Msg.JobCompleted(plan.JobId, 0, affected));
            _jobCancellations.TryRemove(plan.JobId, out _);
            jobCts.Dispose();
        }
    }

    private static bool IsFileProblem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;

    private static ImmutableArray<string> ReversalDirectories(ReversalPlan plan)
    {
        var dirs = new List<string>();
        foreach (var item in plan.Items)
        {
            foreach (var path in (string?[])[item.Record.Source, item.Record.Destination])
            {
                if (Path.GetDirectoryName(path) is { Length: > 0 } parent
                    && !dirs.Exists(d => string.Equals(d, parent, StringComparison.OrdinalIgnoreCase)))
                {
                    dirs.Add(parent);
                }
            }
        }

        return [.. dirs];
    }

    /// <summary>Does one row; returns why it is not fully done, or <c>null</c>.</summary>
    private static string? Reverse(Reversal action, Transfer? transfer, JobProgressState progress, CancellationToken token)
    {
        switch (action)
        {
            case Reversal.MoveBack move when transfer is null:
                if (Directory.Exists(move.From))
                {
                    Directory.Move(move.From, move.To);
                }
                else
                {
                    File.Move(move.From, move.To, overwrite: false);
                }

                return null;
            case Reversal.MoveBack:
                CopyNew(transfer!, progress, token);
                return DeleteTransferred(transfer!) ? null : "戻しましたが、移動先に残った項目を消せませんでした";
            case Reversal.CopyAgain:
                CopyNew(transfer!, progress, token);
                return null;
            case Reversal.MakeFolder folder:
                Directory.CreateDirectory(folder.Path);
                return null;
            default:
                return "この操作はここでは実行できません";
        }
    }

    /// <summary>What a row has to copy, or <c>null</c> when it is a plain move, a new folder, or gone.</summary>
    private static Transfer? ScanTransfer(Reversal action)
    {
        var (from, to) = action switch
        {
            Reversal.CopyAgain copy => (copy.From, copy.To),
            Reversal.MoveBack move when !string.Equals(
                Path.GetPathRoot(move.From), Path.GetPathRoot(move.To), StringComparison.OrdinalIgnoreCase) => (move.From, move.To),
            _ => (null, null),
        };
        if (from is null || to is null || !Path.Exists(from))
        {
            return null;
        }

        var transfer = new Transfer();
        ScanInto(transfer, from, to);
        return transfer;
    }

    private static void ScanInto(Transfer transfer, string from, string to)
    {
        FileSystemInfo info = Directory.Exists(from) ? new DirectoryInfo(from) : new FileInfo(from);

        // Following a link would copy, and for a move then delete, what it points at.
        if (info.LinkTarget is not null)
        {
            throw new IOException($"リンクを含むため戻せません ({info.Name})");
        }

        if (info is FileInfo file)
        {
            transfer.Files.Add((from, to));
            transfer.Bytes += file.Length;
            return;
        }

        transfer.Directories.Add((from, to));
        foreach (var entry in Directory.GetFileSystemEntries(from))
        {
            ScanInto(transfer, entry, Path.Combine(to, Path.GetFileName(entry)));
        }
    }

    /// <summary>
    /// Copies to places where nothing is. Stopped or failed part-way, it takes away the files and
    /// folders it made itself, and only those.
    /// </summary>
    private static void CopyNew(Transfer transfer, JobProgressState progress, CancellationToken token)
    {
        var madeFiles = new List<string>();
        var madeDirectories = new List<string>();
        try
        {
            foreach (var (_, to) in transfer.Directories)
            {
                if (Path.Exists(to))
                {
                    throw new IOException("同名の項目があります");
                }

                Directory.CreateDirectory(to);
                madeDirectories.Add(to);
            }

            var buffer = new byte[BufferSize];
            foreach (var (from, to) in transfer.Files)
            {
                token.ThrowIfCancellationRequested();
                using (var source = new FileStream(
                    from, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
                using (var dest = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                {
                    madeFiles.Add(to);
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        dest.Write(buffer, 0, read);
                        progress.AddBytes(read);
                        progress.MaybePost(force: false);
                    }
                }

                File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
                File.SetAttributes(to, File.GetAttributes(from));
            }
        }
        catch (Exception)
        {
            foreach (var file in madeFiles)
            {
                // A finished file carries the source's attributes, and a read-only one cannot be deleted.
                TryClearReadOnly(file);
                TryDeleteIncompleteFile(file);
            }

            for (var i = madeDirectories.Count - 1; i >= 0; i--)
            {
                TryDeleteEmptyDirectory(madeDirectories[i]);
            }

            throw;
        }
    }

    /// <summary>Deletes what <see cref="CopyNew"/> copied; whether all of it went.</summary>
    private static bool DeleteTransferred(Transfer transfer)
    {
        foreach (var (from, _) in transfer.Files)
        {
            TryClearReadOnly(from);
            TryDeleteIncompleteFile(from);
        }

        for (var i = transfer.Directories.Count - 1; i >= 0; i--)
        {
            TryDeleteEmptyDirectory(transfer.Directories[i].From);
        }

        return !Path.Exists(transfer.Directories.Count > 0 ? transfer.Directories[0].From : transfer.Files[0].From);
    }

    private static void TryClearReadOnly(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Deleting it afterwards fails too, and that is what counts.
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not empty (something else was put in it) or in use: it stays.
        }
    }

    /// <summary>One row's files and folders, outermost folder first.</summary>
    private sealed class Transfer
    {
        public List<(string From, string To)> Directories { get; } = [];

        public List<(string From, string To)> Files { get; } = [];

        public long Bytes { get; set; }
    }
}
