using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Zurari.Core;

namespace Zurari.Shell;

/// <summary>
/// The undo of a copy or a new folder (7e): sends what was made to the recycle bin, in batches so it
/// can report progress and be cancelled between them.
/// </summary>
public sealed partial class ShellEffectExecutor
{
    private const int RecycleBatch = 50;

    /// <summary>Recycle jobs not finished yet, and whether each has been asked to stop.</summary>
    private readonly ConcurrentDictionary<int, bool> recycling = new();

    private void ExecuteRecycleReversals(ReversalPlan plan)
    {
        var records = ImmutableArray.CreateBuilder<OperationRecord>(plan.Items.Length);
        var cancelled = false;
        for (var start = 0; start < plan.Items.Length; start += RecycleBatch)
        {
            var batch = plan.Items[start..Math.Min(start + RecycleBatch, plan.Items.Length)];
            cancelled = cancelled || (recycling.TryGetValue(plan.JobId, out var stop) && stop);
            if (cancelled)
            {
                foreach (var item in batch)
                {
                    records.Add(item.Record with { Outcome = OperationOutcome.Skipped, Reason = "中止したため未処理" });
                }

                continue;
            }

            post(new Msg.JobProgress(plan.JobId, start, plan.Items.Length, 0, 0, LastSegment(batch[0].Record.Source ?? string.Empty)));
            RecycleItems(batch, records);
        }

        recycling.TryRemove(plan.JobId, out _);
        var sources = ImmutableArray.CreateBuilder<string>(plan.Items.Length);
        var anyHandled = false;
        foreach (var record in records)
        {
            sources.Add(record.Source ?? string.Empty);
            anyHandled |= record.Outcome != OperationOutcome.Skipped;
        }

        if (anyHandled)
        {
            post(new Msg.OperationFinished(plan.Kind, DateTime.Now, records.ToImmutable(), plan));
        }

        var affected = DistinctParents(sources.ToImmutable());
        post(cancelled ? new Msg.JobCancelled(plan.JobId, affected) : new Msg.JobCompleted(plan.JobId, 0, affected));
    }

    /// <summary>
    /// Recycles one batch. Each row's outcome is whether its item is really gone afterwards, so one
    /// that is in use does not make the others read as failed.
    /// </summary>
    private static void RecycleItems(ImmutableArray<ReversalItem> batch, ImmutableArray<OperationRecord>.Builder records)
    {
        var reasons = new string?[batch.Length];
        string? batchReason = null;
        object? fileOperation = null;
        var items = new List<FileOperationInterop.IShellItem>();
        try
        {
            fileOperation = new FileOperationInterop.FileOperation();
            var op = (FileOperationInterop.IFileOperation)fileOperation;
            ThrowIfFailed(
                op.SetOperationFlags(
                    FileOperationInterop.FOF_ALLOWUNDO
                    | FileOperationInterop.FOF_NOCONFIRMATION
                    | FileOperationInterop.FOF_WANTNUKEWARNING
                    | FileOperationInterop.FOF_SILENT
                    | FileOperationInterop.FOF_NOERRORUI),
                "SetOperationFlags");

            for (var i = 0; i < batch.Length; i++)
            {
                try
                {
                    var hr = FileOperationInterop.SHCreateItemFromParsingName(
                        ((Reversal.Recycle)batch[i].Action).Path, IntPtr.Zero, FileOperationInterop.IidIShellItem, out var item);
                    ThrowIfFailed(hr, "SHCreateItemFromParsingName");
                    items.Add(item);
                    ThrowIfFailed(op.DeleteItem(item, IntPtr.Zero), "DeleteItem");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    reasons[i] = ex.Message;
                }
            }

            if (items.Count > 0)
            {
                ThrowIfFailed(op.PerformOperations(), "PerformOperations");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            batchReason = ex.Message;
        }
        finally
        {
            foreach (var item in items)
            {
                Marshal.ReleaseComObject(item);
            }

            if (fileOperation is not null)
            {
                Marshal.ReleaseComObject(fileOperation);
            }
        }

        for (var i = 0; i < batch.Length; i++)
        {
            var record = batch[i].Record;
            var reason = reasons[i]
                ?? (System.IO.Path.Exists(((Reversal.Recycle)batch[i].Action).Path)
                    ? batchReason ?? "ごみ箱へ送れませんでした (使用中か、権限がありません)"
                    : null);
            records.Add(reason is null ? record : record with { Outcome = OperationOutcome.Failed, Reason = reason });
        }
    }
}
