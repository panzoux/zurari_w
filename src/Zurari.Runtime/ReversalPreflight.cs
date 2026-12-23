using System.Collections.Immutable;
using Zurari.Core;

namespace Zurari.Runtime;

/// <summary>
/// Whether an undo or a redo (7e) can go ahead, looking at the disk as it is now. Changes nothing.
/// Asked for the whole plan before it starts, and again for each row just before it is moved.
/// </summary>
internal static class ReversalPreflight
{
    /// <summary>
    /// How much later than the report a copy's time may be and still count as untouched: FAT and some
    /// shares round times up to two seconds.
    /// </summary>
    private static readonly TimeSpan Rounding = TimeSpan.FromSeconds(2);

    /// <summary>The rows of <paramref name="plan"/> that cannot be put back, with the reason.</summary>
    public static ImmutableArray<ReversalBlock> Check(ReversalPlan plan)
    {
        var blocked = ImmutableArray.CreateBuilder<ReversalBlock>();
        foreach (var item in plan.Items)
        {
            string? reason;
            try
            {
                reason = Problem(item.Action, plan);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                reason = ex.Message;
            }

            if (reason is not null)
            {
                blocked.Add(new ReversalBlock(item.Row, reason));
            }
        }

        return blocked.ToImmutable();
    }

    /// <summary>Why <paramref name="action"/> cannot be done now, or <c>null</c>.</summary>
    public static string? Problem(Reversal action, ReversalPlan plan) => action switch
    {
        Reversal.MoveBack move => Transfer(move.From, move.To, plan),
        Reversal.CopyAgain copy => Transfer(copy.From, copy.To, plan),
        Reversal.MakeFolder folder => Place(folder.Path, plan),
        Reversal.Recycle recycle => Recyclable(recycle.Path, plan),
        _ => "この操作は取り消せません",
    };

    private static string? Transfer(string from, string to, ReversalPlan plan)
    {
        if (!Path.Exists(from))
        {
            return "項目がなくなっています";
        }

        // A rename that only changed the case finds itself at the old name.
        return string.Equals(from, to, StringComparison.OrdinalIgnoreCase) ? null : Place(to, plan);
    }

    /// <summary>Whether something can be put at <paramref name="path"/>: nothing there, and a folder to hold it.</summary>
    private static string? Place(string path, ReversalPlan plan)
    {
        if (Path.Exists(path))
        {
            return (plan.IsUndo ? "元の場所" : "行き先") + "に同名の項目があります";
        }

        return Path.GetDirectoryName(path) is { } parent && Directory.Exists(parent)
            ? null
            : (plan.IsUndo ? "元の" : "行き先の") + "フォルダーがなくなっています";
    }

    private static string? Recyclable(string path, ReversalPlan plan)
    {
        if (!Path.Exists(path))
        {
            return "項目がなくなっています";
        }

        if (plan.Kind == OperationKind.NewFolder)
        {
            foreach (var _ in Directory.EnumerateFileSystemEntries(path))
            {
                return "フォルダーの中に項目があります";
            }

            return null;
        }

        var latest = plan.DoneAt + Rounding;
        if (!Directory.Exists(path))
        {
            return File.GetLastWriteTime(path) > latest ? "コピーのあとに変更されています" : null;
        }

        // Files only: a folder's own time also moves when something in it is undone. A file's creation
        // time catches one copied in later with an old write time. Links are not followed.
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false,
        };
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            if (file.LastWriteTime > latest || file.CreationTime > latest)
            {
                return $"コピーのあとに中が変更されています ({file.Name})";
            }
        }

        return null;
    }
}
