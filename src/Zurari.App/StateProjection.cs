using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Media;
using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// Pure mapping from <see cref="AppState"/> (Core) to the view-model shapes
/// <see cref="Zurari.Controls.ColumnBrowser"/> understands. No I/O, no decisions beyond display
/// formatting — everything here is a straight projection of already-decided state.
/// </summary>
internal static class StateProjection
{
    private static readonly string[] SizeUnits = ["KB", "MB", "GB", "TB", "PB"];

    /// <summary>
    /// Everything <see cref="Project"/> reads, as a value two renders can compare: when the key is
    /// unchanged the projection would be too, so the render skips handing the browser new rows (which
    /// would yank back the user's scroll position - Phase 5 bug B3).
    /// </summary>
    /// <remarks>
    /// The key must cover everything <see cref="Project"/> reads: the pane's columns (by array
    /// reference) and focused column, whether the pane is the focused one (an unfocused pane draws no
    /// focused column), and <see cref="AppState.CutPending"/> (by array reference; it dims rows).
    /// It also covers an open search's matches (by array reference): they highlight rows, and typing
    /// a query that matches nothing changes them without touching the columns.
    /// The transfer destination is in it because it depends on the other pane too: moving the cursor
    /// there can move the frame here.
    /// Add to it whenever <see cref="Project"/> starts reading something else.
    /// The guard that compares keys is kept per screen row, not per pane, so the key also names the
    /// pane: a swap or a tab switch puts another pane in the row, and that pane's untouched
    /// <c>Columns</c> array must not look like "nothing changed".
    /// </remarks>
    public static RenderKeyValue RenderKey(AppState state, Pane pane)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(pane);

        return new RenderKeyValue(
            pane.Id, pane.Columns, pane.FocusedColumn, pane.Id == state.Focused.Id, state.CutPending, pane.Search?.Matches ?? default,
            TransferColumn(state, pane));
    }

    /// <summary>See <see cref="RenderKey"/>. Arrays compare by reference, which is the point.</summary>
    internal readonly record struct RenderKeyValue(
        PaneId Pane,
        System.Collections.Immutable.ImmutableArray<Column> Columns,
        int FocusedColumn,
        bool PaneFocused,
        System.Collections.Immutable.ImmutableArray<string> CutPending,
        System.Collections.Immutable.ImmutableArray<int> SearchMatches,
        int TransferColumn);

    /// <summary>The column of <paramref name="pane"/> whose cursor row <c>c</c> / <c>m</c> would copy or move into, or -1.</summary>
    private static int TransferColumn(AppState state, Pane pane) =>
        pane.Id != state.Focused.Id && Transition.CurrentTransferDestination(state) is { Row: { } row } ? row.Index : -1;

    /// <summary>
    /// Projects every column of <paramref name="pane"/> into a <see cref="Controls.ColumnVm"/>.
    /// Only the focused pane's focused column is drawn as focused; an unfocused pane projects none,
    /// so its cursor rows get the weak highlight unfocused columns already use (dimming). Its own
    /// focused column is marked in grey instead, and the row a copy or move would go into is framed.
    /// <paramref name="iconResolver"/> is optional so callers without a shell (tests, headless
    /// runs) can omit it — entries then simply project with a <c>null</c> icon.
    /// </summary>
    public static IReadOnlyList<Controls.ColumnVm> Project(
        AppState state,
        Pane pane,
        Func<Entry, ImageSource?>? iconResolver = null,
        ProjectionCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(pane);

        // Built once per Project call (not per column/entry) - CutPending is a flat list of full
        // paths shared across every column, so a HashSet lookup here is what keeps the per-entry
        // membership check cheap instead of an O(entries * CutPending) scan.
        var cutPending = state.CutPending.IsDefaultOrEmpty
            ? null
            : new HashSet<string>(state.CutPending, StringComparer.OrdinalIgnoreCase);

        var paneIsFocused = pane.Id == state.Focused.Id;
        var transferColumn = TransferColumn(state, pane);
        var result = new Controls.ColumnVm[pane.Columns.Length];
        for (var i = 0; i < pane.Columns.Length; i++)
        {
            var matches = pane.Search is { } search && search.ColumnIndex == i ? search.Matches : default;
            result[i] = ProjectColumn(
                pane.Columns[i], isFocused: paneIsFocused && i == pane.FocusedColumn, iconResolver, cutPending, cache, i, state.CutPending, matches) with
            {
                IsActiveInUnfocusedPane = !paneIsFocused && i == pane.FocusedColumn,
                IsTransferTarget = i == transferColumn,
            };
        }

        cache?.Trim(pane.Columns.Length);

        return result;
    }

    private static Controls.ColumnVm ProjectColumn(
        Column column,
        bool isFocused,
        Func<Entry, ImageSource?>? iconResolver,
        HashSet<string>? cutPending,
        ProjectionCache? cache,
        int columnIndex,
        ImmutableArray<string> cutPendingKey,
        ImmutableArray<int> searchMatches)
    {
        // Reusing the array instance is the whole point - see ProjectionCache. The ColumnVm around
        // it is still rebuilt (its Title and CursorIndex do change), but that is one small object.
        var entries = cache?.TryReuse(columnIndex, column, cutPendingKey, searchMatches);
        if (entries is null)
        {
            entries = new Controls.EntryVm[column.Entries.Length];

            // Matches are ascending indices, so one pass walks them alongside the rows.
            var nextMatch = 0;
            var matches = searchMatches.IsDefault ? [] : searchMatches;
            for (var i = 0; i < column.Entries.Length; i++)
            {
                var isMatch = nextMatch < matches.Length && matches[nextMatch] == i;
                if (isMatch)
                {
                    nextMatch++;
                }

                entries[i] = ProjectEntry(
                    column.Entries[i], iconResolver, column.Location, cutPending, column.CollapsedGroups, isMatch);
            }

            cache?.Store(columnIndex, column, cutPendingKey, searchMatches, entries);
        }

        return new Controls.ColumnVm(
            Title: ProjectTitle(column),
            Entries: entries,
            CursorIndex: column.Cursor,
            IsFocused: isFocused);
    }

    private static string ProjectTitle(Column column)
    {
        var baseTitle = column.Location switch
        {
            Location.Drives => DrivesLabel,
            Location.RealDirectory directory => LastPathSegment(directory.Path),
            var other => other.FilesystemPath is { } path ? LastPathSegment(path) : string.Empty,
        };

        return column.Load switch
        {
            LoadState.Error => baseTitle + " (エラー)",
            LoadState.Loading when column.Entries.Length == 0 => baseTitle + " …",
            _ => baseTitle,
        };
    }

    private static string LastPathSegment(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        if (trimmed.Length == 0)
        {
            // A bare drive root like "C:\" trims to "C:".
            return path.TrimEnd('\\', '/');
        }

        var separatorIndex = trimmed.LastIndexOfAny(['\\', '/']);
        return separatorIndex < 0 ? trimmed : trimmed[(separatorIndex + 1)..];
    }

    /// <summary>Everything before the last segment of <paramref name="path"/>, without its trailing separator.</summary>
    private static string ParentPath(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var separatorIndex = trimmed.LastIndexOfAny(['\\', '/']);
        return separatorIndex <= 0 ? string.Empty : trimmed[..separatorIndex];
    }

    private static Controls.EntryVm ProjectEntry(
        Entry entry,
        Func<Entry, ImageSource?>? iconResolver,
        Location columnLocation,
        HashSet<string>? cutPending,
        ImmutableHashSet<string> collapsedGroups,
        bool isSearchMatch)
    {
        // A header is a label, not a place: no path, no icon, no size or date column. It does carry
        // whether its section is collapsed, which is what its hover control reads.
        if (entry.Kind == EntryKind.Header)
        {
            return new(
                Name: entry.Label,
                Kind: Controls.EntryKind.Header,
                IsMarked: false,
                SizeText: null,
                DateText: null,
                IsSectionCollapsed: entry.Group is { } group && collapsedGroups.Contains(group));
        }

        var fullPath = entry.Target is { } target
            ? target.FilesystemPath
            : columnLocation.ChildPath(entry.Name);
        return new(
            // What the user reads. Differs from Entry.Name in the drive pane, where the name is the
            // target path so that two favorites called the same thing stay distinguishable.
            Name: entry.Label,
            Kind: ProjectKind(entry.Kind),
            IsMarked: entry.IsMarked,
            SizeText: ProjectSize(entry),
            DateText: ProjectDate(entry.Modified),
            Icon: iconResolver?.Invoke(entry),
            IsCut: fullPath is not null && (cutPending?.Contains(fullPath) ?? false),
            IsSearchMatch: isSearchMatch);
    }

    private static Controls.EntryKind ProjectKind(EntryKind kind) => kind switch
    {
        EntryKind.Drive => Controls.EntryKind.Drive,
        EntryKind.Directory => Controls.EntryKind.Directory,
        EntryKind.Header => Controls.EntryKind.Header,
        _ => Controls.EntryKind.File,
    };

    private static string? ProjectSize(Entry entry)
    {
        if (entry.Kind != EntryKind.File || entry.SizeBytes < 0)
        {
            return null;
        }

        return FormatBytes(entry.SizeBytes);
    }

    /// <summary>
    /// Human-readable byte count ("512 B", "1.0 KB", "1.0 MB", ...), shared by file-size display
    /// (<see cref="ProjectSize"/>) and job progress display (<see cref="ProjectJobs"/>).
    /// </summary>
    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        double size = bytes;
        var unitIndex = -1;
        while (size >= 1024 && unitIndex < SizeUnits.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return size.ToString("F1", CultureInfo.InvariantCulture) + " " + SizeUnits[unitIndex];
    }

    private static string? ProjectDate(DateTime modified) =>
        modified == default ? null : modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// View model for a single row in the job strip (see <see cref="ProjectJobs"/>).
    /// </summary>
    /// <param name="JobId">Identifies the underlying <see cref="Job"/>, for dispatching
    /// <see cref="Msg.JobCancelRequested"/> / <see cref="Msg.JobDismissed"/> from the UI.</param>
    /// <param name="Description">Short summary of what the job is doing, e.g. "コピー: dest へ (3件)".</param>
    /// <param name="Detail">Secondary line: current file + progress, or a status message.</param>
    /// <param name="ProgressFraction">0..1 byte-based completion ratio (0 when unknown).</param>
    /// <param name="IsIndeterminate">True while running but the total size is not yet known.</param>
    /// <param name="IsRunning">True while Queued or Running (cancel button should show).</param>
    /// <param name="IsFinished">True once Completed/Failed/Cancelled (dismiss button should show).</param>
    /// <param name="StatusLabel">Short status word for the row (待機中/実行中/完了/失敗/キャンセル済み/確認中).</param>
    /// <param name="IsWaitingConflict">
    /// True while <see cref="JobStatus.WaitingConflict"/> - the row should show the 上書き/スキップ/
    /// 中止 conflict-resolution buttons instead of (or alongside) the ordinary cancel button.
    /// </param>
    internal sealed record JobVm(
        int JobId,
        string Description,
        string Detail,
        double ProgressFraction,
        bool IsIndeterminate,
        bool IsRunning,
        bool IsFinished,
        string StatusLabel,
        bool IsWaitingConflict = false);

    /// <summary>
    /// Projects every job in <paramref name="state"/> into a <see cref="JobVm"/>, in the order they
    /// appear in <see cref="AppState.Jobs"/>. Pure - no I/O, no decisions beyond display formatting.
    /// </summary>
    public static IReadOnlyList<JobVm> ProjectJobs(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var result = new JobVm[state.Jobs.Length];
        for (var i = 0; i < state.Jobs.Length; i++)
        {
            result[i] = ProjectJob(state.Jobs[i]);
        }

        return result;
    }

    private static JobVm ProjectJob(Job job)
    {
        if (job.Reversal is { } reversal)
        {
            var bytes = job.TotalBytes > 0 ? $" ({FormatBytes(job.DoneBytes)}/{FormatBytes(job.TotalBytes)})" : string.Empty;
            return new JobVm(
                job.JobId,
                $"{ReversalName(reversal.IsUndo, reversal.Kind)} ({reversal.Items.Length}件)",
                job.Status == JobStatus.Queued ? "待機中" : $"{job.CurrentFile} — {job.DoneFiles}/{job.TotalFiles}{bytes}",
                job.TotalBytes > 0
                    ? job.DoneBytes / (double)job.TotalBytes
                    : job.TotalFiles > 0 ? job.DoneFiles / (double)job.TotalFiles : 0,
                IsIndeterminate: false,
                IsRunning: true,
                IsFinished: false,
                job.Status == JobStatus.Queued ? "待機中" : "実行中");
        }

        var kindLabel = job.Kind == JobKind.Copy ? "コピー" : "移動";
        var destName = LastPathSegment(job.DestDir);
        var count = job.TotalFiles > 0 ? job.TotalFiles : job.Sources.Length;
        var description = $"{kindLabel}: {destName} へ ({count}件)";

        var (detail, statusLabel) = job.Status switch
        {
            JobStatus.Queued => ("待機中", "待機中"),
            JobStatus.Running => (
                $"{job.CurrentFile} — {job.DoneFiles}/{job.TotalFiles} "
                + $"({FormatBytes(job.DoneBytes)}/{FormatBytes(job.TotalBytes)})",
                "実行中"),
            JobStatus.Completed => (
                job.SkippedFiles > 0 ? $"完了 (スキップ {job.SkippedFiles}件)" : "完了",
                "完了"),
            JobStatus.Failed => ($"失敗: {job.Error}", "失敗"),
            JobStatus.Cancelled => ("キャンセル済み", "キャンセル済み"),
            JobStatus.WaitingConflict => (
                job.Conflict is { } asked ? $"同名 {asked.Index}/{asked.Total} を確認中" : "同名を確認中", "確認中"),
            _ => (string.Empty, string.Empty),
        };

        var progressFraction = job.TotalBytes > 0 ? job.DoneBytes / (double)job.TotalBytes : 0;
        var isIndeterminate = job.Status == JobStatus.Running && job.TotalBytes == 0;
        var isRunning = job.Status is JobStatus.Queued or JobStatus.Running;
        var isFinished = job.Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;
        var isWaitingConflict = job.Status == JobStatus.WaitingConflict;

        return new JobVm(
            job.JobId, description, detail, progressFraction, isIndeterminate, isRunning, isFinished, statusLabel,
            isWaitingConflict);
    }

    /// <summary>
    /// View model for the preview pane (see <see cref="ProjectPreview"/>). Carries the raw
    /// <see cref="Pane.Preview"/> data straight through - <see cref="Zurari.App.MainWindow"/>
    /// is the one that decides how to render each <see cref="Kind"/> (Image bytes -&gt;
    /// <c>BitmapImage</c> is wiring, not projection logic).
    /// </summary>
    /// <param name="Generation">
    /// Mirrors <see cref="PreviewState.Generation"/> so the renderer can cache the last
    /// <c>BitmapImage</c> it decoded and skip re-decoding on an unrelated re-render.
    /// </param>
    /// <param name="FileName">
    /// The name to show for the previewed file, or <c>null</c> when <see cref="Kind"/> is
    /// <see cref="PreviewKind.None"/>. Normally the last segment of <see cref="PreviewState.Path"/>;
    /// for a file in the recycle bin, the name it had before it was deleted, since the bin's own
    /// storage name (<c>$R00L0W8.txt</c>) identifies nothing.
    /// </param>
    /// <param name="OriginalDirectory">
    /// The folder a deleted file came out of, or <c>null</c> for anything not in the recycle bin.
    /// Shown above the name: in a bin of hundreds it is often the only thing telling two identically
    /// named files apart.
    /// </param>
    /// <param name="Kind">What to render.</param>
    /// <param name="Text">
    /// Decoded text body when <see cref="Kind"/> is <see cref="PreviewKind.Text"/>. When
    /// <see cref="Kind"/> is <see cref="PreviewKind.Binary"/>, this is the type label from
    /// <see cref="PreviewState.Text"/> followed by a <see cref="HexDump.Format"/> of
    /// <see cref="ImageBytes"/> - so the App layer can show both in the same monospace box it
    /// already uses for <see cref="PreviewKind.Text"/>, no separate widget needed.
    /// </param>
    /// <param name="ImageBytes">
    /// Whole-file bytes when <see cref="Kind"/> is <see cref="PreviewKind.Image"/> - or a thumbnail
    /// standing in for a video or document.
    /// </param>
    /// <param name="Error">Set when the most recent load for this generation failed.</param>
    /// <param name="MetadataText">
    /// Finder-inspector-style metadata block (file name, size, dates, and - for images - pixel
    /// resolution and bit depth), one line per fact, already formatted for display - see
    /// <see cref="FormatMetadata"/>. Empty string when <see cref="PreviewState.Metadata"/> is
    /// <c>null</c> (nothing loaded yet, or the load failed before any metadata arrived).
    /// </param>
    /// <summary>
    /// The capacity panel's numbers, already formatted: how full a volume is, or how much is in the
    /// recycle bin.
    /// </summary>
    /// <param name="UsedFraction">
    /// How full, 0 to 1, for sizing the bar. <c>null</c> when there is no capacity to be a fraction
    /// of - the bin has a size but no limit - and the bar is then not drawn at all.
    /// </param>
    /// <param name="Free">What is left, or <c>null</c> when there is no total to subtract from.</param>
    /// <param name="Summary">
    /// The one line above the bar: <c>"412.7 GB / 931.5 GB 使用中"</c>, or the reason there are no
    /// figures - <c>"準備できていません"</c> for a drive with nothing in it.
    /// </param>
    internal sealed record CapacityVm(
        double? UsedFraction,
        string? Free,
        string Summary);

    internal sealed record PreviewVm(
        int Generation,
        string? FileName,
        string? OriginalDirectory,
        CapacityVm? Capacity,
        PreviewKind Kind,
        string? Text,
        ImmutableArray<byte> ImageBytes,
        string? Error,
        string MetadataText)
    {
        /// <summary>
        /// Text of the link that tries a timed-out preview again, naming how long the next try will
        /// wait. <c>null</c> when there is nothing to retry.
        /// </summary>
        public string? RetryLink { get; init; }

        /// <summary>Said instead of the link once the last try has timed out too. <c>null</c> otherwise.</summary>
        public string? GaveUp { get; init; }

        /// <summary>Nothing to show: no file, no error, no metadata.</summary>
        public static PreviewVm Empty { get; } =
            new(0, null, null, null, PreviewKind.None, null, [], null, string.Empty);
    }

    /// <summary>
    /// Projects <paramref name="pane"/>'s <see cref="Pane.Preview"/> into a <see cref="PreviewVm"/>. Pure -
    /// no I/O, no decisions beyond display formatting (the file name, the metadata block).
    /// </summary>
    public static PreviewVm ProjectPreview(AppState state, Pane pane)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(pane);

        var preview = pane.Preview;

        // A deleted file is named and placed by where it came from, not by where the bin keeps it.
        var displayPath = preview.OriginalPath ?? preview.Path;
        var fileName = displayPath is null ? null : LastPathSegment(displayPath);
        var originalDirectory = preview.OriginalPath is null ? null : ParentPath(preview.OriginalPath);
        var text = preview.Kind switch
        {
            PreviewKind.Binary => FormatBinaryText(preview),

            // An image's Text is a type label for the metadata block, never a body to show.
            PreviewKind.Image => null,
            _ => preview.Text,
        };
        var metadataText = FormatMetadata(preview);
        return new PreviewVm(
            preview.Generation,
            fileName,
            originalDirectory,
            ProjectCapacity(preview.Capacity),
            preview.Kind,
            text,
            preview.ImageBytes,
            preview.Error,
            metadataText)
        {
            // A timeout is the one failure worth another try, waiting longer; once the last try has
            // timed out too, the pane says so rather than offering a link that would do nothing.
            RetryLink = preview.CanRetry
                ? $"再試行 ({(int)PreviewState.WaitFor(preview.Attempt + 1).TotalSeconds} 秒)"
                : null,
            GaveUp = preview.TimedOut && !preview.CanRetry
                ? $"{(int)PreviewState.WaitFor(preview.Attempt).TotalSeconds} 秒待っても作れませんでした"
                : null,
        };
    }

    /// <summary>Formats a <see cref="PreviewCapacity"/> for display, or <c>null</c> when there is none.</summary>
    private static CapacityVm? ProjectCapacity(PreviewCapacity? capacity)
    {
        if (capacity is null)
        {
            return null;
        }

        var summary = (capacity.UsedBytes, capacity.TotalBytes) switch
        {
            (long used, long total) => $"{FormatBytes(used)} / {FormatBytes(total)} 使用中",
            (long used, null) => FormatBytes(used),
            _ => capacity.Status ?? "サイズ不明",
        };

        return new CapacityVm(
            capacity.UsedFraction,
            capacity.FreeBytes is { } free ? FormatBytes(free) : null,
            summary);
    }

    /// <summary>
    /// Builds the metadata-block lines (see <see cref="PreviewVm.MetadataText"/>), Finder-inspector
    /// style: file name, a kind label, human-readable size (plus the exact byte count),
    /// created/modified timestamps, and - only when <see cref="PreviewMetadata.PixelWidth"/>/
    /// <see cref="PreviewMetadata.PixelHeight"/>/<see cref="PreviewMetadata.BitsPerPixel"/> are
    /// present - resolution and bit depth. Empty string when there is no metadata to show.
    /// </summary>
    private static string FormatMetadata(PreviewState preview)
    {
        if (preview.Capacity is { } capacity)
        {
            return FormatCapacityMetadata(capacity);
        }

        var metadata = preview.Metadata;
        if (metadata is null)
        {
            return string.Empty;
        }

        var lines = new List<string>
        {
            $"ファイル名: {metadata.FileName}",
            $"種類: {PreviewKindLabel(preview)}",
            $"サイズ: {FormatBytes(metadata.SizeBytes)} ({metadata.SizeBytes.ToString("N0", CultureInfo.InvariantCulture)} バイト)",
            $"作成日時: {metadata.Created.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}",
            $"更新日時: {metadata.Modified.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}",
        };

        if (metadata.PixelWidth is int width && metadata.PixelHeight is int height)
        {
            lines.Add($"解像度: {width} × {height}");
        }

        if (metadata.BitsPerPixel is int bitsPerPixel)
        {
            lines.Add($"色深度: {bitsPerPixel} bit");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// The metadata block for a volume or the bin: what it is, then the figures behind the bar.
    /// </summary>
    private static string FormatCapacityMetadata(PreviewCapacity capacity)
    {
        var lines = new List<string>
        {
            $"名前: {capacity.Title}",
            $"種類: {capacity.TypeName}",
        };

        if (capacity.Status is { } status)
        {
            lines.Add($"状態: {status}");
        }

        if (capacity.ItemCount is { } count)
        {
            lines.Add($"項目数: {count.ToString("N0", CultureInfo.InvariantCulture)} 件");
        }

        if (capacity.TotalBytes is { } total)
        {
            lines.Add($"容量: {FormatBytes(total)}");
        }

        if (capacity.UsedBytes is { } used)
        {
            lines.Add($"使用済み: {FormatBytes(used)}");
        }

        if (capacity.FreeBytes is { } free)
        {
            lines.Add($"空き: {FormatBytes(free)}");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Short "種類" (kind) label for the metadata block. Binary reuses the
    /// <see cref="FileTypeDetector"/> label already carried in <see cref="PreviewState.Text"/> for
    /// that kind (e.g. "PE Executable") since it is more informative than a generic word. Image does
    /// the same when the picture is a thumbnail of something else ("PDF Document"), and says
    /// 画像ファイル for an actual image; Text gets a plain Japanese label.
    /// </summary>
    private static string PreviewKindLabel(PreviewState preview) => preview.Kind switch
    {
        // A thumbnail standing in for a video or a document carries that file's own type.
        PreviewKind.Image => preview.Text ?? "画像ファイル",
        PreviewKind.Text => "テキストファイル",
        PreviewKind.Binary => preview.Text ?? "バイナリファイル",
        _ => "",
    };

    /// <summary>
    /// Builds the Binary-kind display text: the type label (<see cref="PreviewState.Text"/>) as a
    /// header line, then a blank line, then a <see cref="HexDump.Format"/> of the carried head
    /// bytes - or just the label alone when there are no bytes to dump (e.g. a
    /// <see cref="Msg.PreviewFailed"/> raced in before any bytes arrived).
    /// </summary>
    private static string FormatBinaryText(PreviewState preview)
    {
        var label = preview.Text ?? "バイナリファイル";
        if (preview.ImageBytes.IsEmpty)
        {
            return label;
        }

        return label + "\n\n" + HexDump.Format(preview.ImageBytes.AsSpan());
    }

    /// <summary>What <see cref="ProjectRename"/> decided about one pane's rename editor.</summary>
    internal abstract record RenameView
    {
        private protected RenameView()
        {
        }

        /// <summary>No editor in this pane: there is no rename, or it belongs to another pane.</summary>
        internal sealed record Hidden : RenameView;

        /// <summary>
        /// The rename no longer matches the screen (its column now shows another folder, or its row is
        /// gone). Hide the editor and cancel <paramref name="Rename"/>.
        /// </summary>
        internal sealed record Stale(RenameState Rename) : RenameView;

        /// <summary>Put the editor on row <paramref name="EntryIndex"/> of column <paramref name="ColumnIndex"/>.</summary>
        internal sealed record Shown(int ColumnIndex, int EntryIndex, string Label, string? Error) : RenameView;
    }

    /// <summary>
    /// Decides whether <paramref name="pane"/> shows the rename editor, and where. Pure - see
    /// <see cref="RenameView"/>.
    /// </summary>
    /// <remarks>
    /// The editor belongs to the pane the rename's column is in; any other pane shows none. A column
    /// index that now holds a different folder than the rename started in (a navigation, a swap)
    /// would put the editor on a same-named row of whatever occupies that index, so that is stale.
    /// </remarks>
    public static RenameView ProjectRename(AppState state, Pane pane)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(pane);

        if (state.Rename is not { } rename
            || rename.At.Pane != pane.Id
            || state.ColumnAt(rename.At) is not { } column)
        {
            return new RenameView.Hidden();
        }

        if (column.Location != rename.Location)
        {
            return new RenameView.Stale(rename);
        }

        for (var i = 0; i < column.Entries.Length; i++)
        {
            if (string.Equals(column.Entries[i].Name, rename.EntryName, StringComparison.Ordinal))
            {
                return new RenameView.Shown(rename.At.Index, i, column.Entries[i].Label, rename.Error);
            }
        }

        // The row went away underneath the editor - a refresh, a delete from elsewhere.
        return new RenameView.Stale(rename);
    }

    /// <summary>
    /// The real directories of every column of every pane, each once. Only those can be watched: a
    /// virtual location (the drive list, and later the recycle bin or the inside of an archive) has
    /// no path for FileSystemWatcher to point at, so it is filtered out here rather than relying on
    /// the watcher to reject it.
    /// </summary>
    public static IReadOnlyList<string> WatchedPaths(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var watchedPaths = new List<string>();
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pane in state.Panes)
        {
            foreach (var column in pane.Columns)
            {
                if (column.Location is Location.RealDirectory directory && seenPaths.Add(directory.Path))
                {
                    watchedPaths.Add(directory.Path);
                }
            }
        }

        return watchedPaths;
    }

    /// <summary>
    /// The path bar and status bar: the full path of what the cursor is on, key hints for the mode
    /// the app is in, and the counts that used to share one line with the path.
    /// </summary>
    /// <param name="Path">Shown in the path bar, above the status bar: the bottom pane's while split.</param>
    /// <param name="Hints">Keys worth knowing right now. Empty when there are none worth showing.</param>
    /// <param name="Summary">Entry count and marks, for the focused pane.</param>
    /// <param name="TopPath">The path between the panes, the top pane's; <c>null</c> with one pane.</param>
    internal sealed record StatusBarVm(string Path, string Hints, string Summary, string? TopPath = null);

    /// <summary>Which mode the bar in the path bar's place is showing.</summary>
    internal enum ModeBarKind
    {
        /// <summary>No mode: the path bar shows.</summary>
        Hidden,

        /// <summary>A <c>/</c> search.</summary>
        Search,

        /// <summary>A Leap.</summary>
        Leap,

        /// <summary>The address bar (Ctrl+L, 7c).</summary>
        Address,
    }

    /// <summary>
    /// The bar a search or Leap is typed into, in the path bar's place.
    /// </summary>
    /// <param name="Kind">Which mode, or hidden.</param>
    /// <param name="Prefix">Before the text box: <c>/</c>, or <c>LEAP</c> and the trail (<c>mapm/</c>).</param>
    /// <param name="Text">What the text box holds - the search text, or Leap's filter in this column.</param>
    /// <param name="Status">After the text box: <c>(2/5)</c>, <c>(0)</c>, <c>[regex]</c>, <c>(no match)</c>.</param>
    /// <param name="IsError">Draw <paramref name="Status"/> as a failure (red): nothing matches, or a bad pattern.</param>
    /// <param name="OnTop">Typed into the top pane's path line instead: the address of that pane, while split.</param>
    internal sealed record ModeBarVm(
        ModeBarKind Kind, string Prefix, string Text, string Status, bool IsError, bool OnTop = false)
    {
        /// <summary>The bar when no mode is open.</summary>
        public static ModeBarVm Hidden { get; } = new(ModeBarKind.Hidden, string.Empty, string.Empty, string.Empty, false);
    }

    /// <summary>Projects the mode bar for the focused pane (the only one that can have a mode open).</summary>
    public static ModeBarVm ProjectModeBar(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var pane = state.Focused;

        if (state.Address is { } address)
        {
            return new ModeBarVm(
                ModeBarKind.Address, "アドレス", address.Text, string.Empty, IsError: false,
                OnTop: state.Panes.Length == 2 && address.Pane == state.Panes[0].Id);
        }

        if (pane.Search is { } search)
        {
            var query = search.Query;
            var pending = query.Pending.IsEmpty ? string.Empty : "*";
            var failed = !query.IsEmpty && search.Matches.IsEmpty && query.Pending.IsEmpty;
            var count = query.IsEmpty
                ? string.Empty
                : failed
                    ? "(0)"
                    : $"({search.MatchIndex + 1}/{search.Matches.Length}{pending})";
            var status = query.IsRegex ? ("[regex] " + count).TrimEnd() : count;
            return new ModeBarVm(ModeBarKind.Search, "/", query.Text, status, failed);
        }

        if (pane.Leap is { } leap)
        {
            var trail = new System.Text.StringBuilder();
            foreach (var step in leap.Trail)
            {
                trail.Append(step.Text).Append('/');
            }

            var column = pane.FocusedColumnOrNull;
            var filter = column?.Filter ?? NameQuery.Empty;
            var noMatch = !filter.IsEmpty && column is { Load: LoadState.Loaded, Entries.IsEmpty: true } && filter.Pending.IsEmpty;
            return new ModeBarVm(
                ModeBarKind.Leap, "LEAP  " + trail, filter.Text, noMatch ? "(no match)" : string.Empty, IsError: false);
        }

        return ModeBarVm.Hidden;
    }

    /// <summary>The open list picker (7c), drawn by <see cref="Zurari.Controls.ListPicker"/>.</summary>
    /// <param name="Title">What is listed - ピン, 履歴, コピー先 (n 件).</param>
    /// <param name="Text">The filter typed so far.</param>
    /// <param name="Rows">The rows that pass the filter, in order.</param>
    /// <param name="Selected">The highlighted row, or -1.</param>
    /// <param name="Count">How many pass of how many there are, e.g. <c>2 / 6</c>.</param>
    internal sealed record PickerVm(
        string Title, string Text, IReadOnlyList<Zurari.Controls.ListPickerItem> Rows, int Selected, string Count);

    /// <summary>Projects the open picker, or <c>null</c> when none is open.</summary>
    public static PickerVm? ProjectPicker(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Picker is not { } picker)
        {
            return null;
        }

        var rows = new List<Zurari.Controls.ListPickerItem>(picker.Visible.Length);
        foreach (var index in picker.Visible)
        {
            var item = picker.Items[index];
            var detail = picker.Kind == PickerKind.Destination && string.Equals(item.Label, item.Path, StringComparison.Ordinal)
                ? "履歴"
                : string.Equals(item.Label, item.Path, StringComparison.Ordinal) ? string.Empty : item.Path;
            rows.Add(new Zurari.Controls.ListPickerItem(item.Label, detail));
        }

        var title = picker.Kind switch
        {
            PickerKind.Bookmarks => "ピン",
            PickerKind.History => "履歴",
            _ => (picker.Transfer!.IsMove ? "移動先" : "コピー先") + $" ({picker.Transfer.Sources.Length} 件)",
        };
        var pending = picker.Query.Pending.IsEmpty ? string.Empty : "*";
        return new PickerVm(
            title, picker.Query.Text, rows, picker.Cursor, $"{picker.Visible.Length}{pending} / {picker.Items.Length}");
    }

    /// <summary>The report window (7d), drawn by <see cref="Zurari.Controls.OperationReportView"/>.</summary>
    /// <param name="Title">The shown report: <c>移動 レポート</c>.</param>
    /// <param name="Counts">When, how many rows, how many can be undone.</param>
    /// <param name="Reports">Every kept report, newest first: <c>14:32 移動 4</c>.</param>
    /// <param name="SelectedReport">The shown report's place in <paramref name="Reports"/>.</param>
    /// <param name="Rows">The shown report's rows.</param>
    /// <param name="SelectedRow">The highlighted row.</param>
    /// <param name="Detail">The highlighted row in full: paths, and why it failed or cannot be undone.</param>
    /// <param name="RowsFocused">The rows have the keys (otherwise the list of reports does).</param>
    /// <param name="Help">The window's own key line, at its bottom.</param>
    /// <param name="UndoColumn">The last column's heading: 取消, or やり直し on an undo's report.</param>
    internal sealed record ReportVm(
        string Title,
        string Counts,
        IReadOnlyList<Zurari.Controls.ReportListItem> Reports,
        int SelectedReport,
        IReadOnlyList<Zurari.Controls.ReportRowItem> Rows,
        int SelectedRow,
        string Detail,
        bool RowsFocused,
        string Help,
        string UndoColumn);

    /// <summary>The undo question's keys.</summary>
    private const string ReversalHelp = "Y 戻せる分だけ実行する  N / Esc 何もしない";

    /// <summary>How many refused rows the undo question names.</summary>
    private const int ReversalReasonLines = 8;

    /// <summary>The report window's keys - its bottom line, and the status bar's while it is open.</summary>
    public static string ReportHelp(bool isUndo) =>
        $"←→ 列を移る  ↑↓ 選ぶ  Space 選択  a 全選択  u {(isUndo ? "やり直す" : "取り消す")}  Enter その場所へ  Esc 閉じる";

    /// <summary>The question before an undo that cannot put everything back (7e).</summary>
    /// <param name="Heading"><c>取り消し: 移動  1 件を戻せます / 1 件は戻せません</c>.</param>
    /// <param name="Reasons">One line per refused row: its name and why.</param>
    /// <param name="CanGo">Something is left to go ahead with.</param>
    /// <param name="Help">Its keys.</param>
    internal sealed record ReversalVm(string Heading, string Reasons, bool CanGo, string Help);

    /// <summary>Projects the undo question, or <c>null</c> when nothing is asked.</summary>
    public static ReversalVm? ProjectReversal(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ReportView?.Check is not { IsAsking: true } check)
        {
            return null;
        }

        var lines = new List<string>(ReversalReasonLines + 1);
        foreach (var block in check.Blocked)
        {
            if (lines.Count == ReversalReasonLines)
            {
                lines.Add($"ほか {check.Blocked.Length - ReversalReasonLines} 件");
                break;
            }

            foreach (var item in check.Plan.Items)
            {
                if (item.Row == block.Row)
                {
                    lines.Add($"{NameOf(item.Record.Source ?? item.Record.Destination ?? string.Empty)}  {block.Reason}");
                }
            }
        }

        var (can, cannot) = check.Plan.IsUndo ? ("を戻せます", "は戻せません") : ("をやり直せます", "はやり直せません");
        var canGo = check.ReadyCount > 0;
        var ready = canGo ? $"{check.ReadyCount} 件{can} / " : string.Empty;
        return new ReversalVm(
            $"{ReversalName(check.Plan.IsUndo, check.Plan.Kind)}  {ready}{check.Blocked.Length} 件{cannot}",
            string.Join(Environment.NewLine, lines),
            canGo,
            canGo ? ReversalHelp : "N / Esc 閉じる");
    }

    private static string ReversalName(bool isUndo, OperationKind kind) =>
        (isUndo ? "取り消し: " : "やり直し: ") + KindName(kind);

    /// <summary>What a report is of: <c>移動</c>, <c>取り消し: 移動</c>, <c>やり直し: 移動</c>.</summary>
    private static string ReportName(OperationReport report) =>
        report.ReversalOf is null ? KindName(report.Kind) : ReversalName(report.IsUndo, report.Kind);

    /// <summary>Projects the open report window, or <c>null</c> when it is closed.</summary>
    public static ReportVm? ProjectReport(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ReportView is not { } view || state.ReportById(view.ReportId) is not { } report)
        {
            return null;
        }

        var reports = new List<Zurari.Controls.ReportListItem>(state.Reports.Length);
        var selectedReport = 0;
        for (var i = 0; i < state.Reports.Length; i++)
        {
            var kept = state.Reports[i];
            reports.Add(new Zurari.Controls.ReportListItem(
                $"{kept.FinishedAt:HH\\:mm} {ReportName(kept)} {kept.Records.Length}"));
            if (kept.Id == report.Id)
            {
                selectedReport = i;
            }
        }

        var rows = new List<Zurari.Controls.ReportRowItem>(report.Records.Length);
        foreach (var record in report.Records)
        {
            rows.Add(ReportRow(report, record));
        }

        var counts = $"{report.FinishedAt:MM-dd HH\\:mm}  {report.Records.Length} 件  {(report.IsUndo ? "やり直せる" : "取り消せる")} {report.UndoableCount}"
            + (view.Ticked.IsEmpty ? string.Empty : $"  選択 {view.Ticked.Count}");
        return new ReportVm(
            ReportName(report) + " レポート",
            counts,
            reports,
            selectedReport,
            rows,
            view.Cursor,
            view.Message ?? ReportDetail(state, report, report.Records[view.Cursor]),
            !view.OnReports,
            ReportHelp(report.IsUndo),
            report.IsUndo ? "やり直し" : "取消");
    }

    private static string KindName(OperationKind kind) => kind switch
    {
        OperationKind.Copy => "コピー",
        OperationKind.Move => "移動",
        OperationKind.Delete => "削除",
        OperationKind.Purge => "完全に削除",
        OperationKind.Rename => "名前変更",
        _ => "新しいフォルダー",
    };

    private static Zurari.Controls.ReportRowItem ReportRow(OperationReport report, OperationRecord record)
    {
        var kind = report.Kind;
        var source = record.Source is { } s ? NameOf(s) : string.Empty;
        var destination = kind switch
        {
            _ when report.IsUndo && record.Destination is null => "ごみ箱",
            OperationKind.Delete => "ごみ箱",
            OperationKind.Purge => "(完全に削除)",
            OperationKind.Rename => record.Destination is { } renamed ? NameOf(renamed) : string.Empty,
            _ => record.Destination is { } d
                ? (record.Source is null ? d : System.IO.Path.GetDirectoryName(d) ?? d)
                : string.Empty,
        };
        var (result, tone) = record.Outcome switch
        {
            OperationOutcome.Ok => ("OK", record.Reversed
                ? Zurari.Controls.ReportRowTone.Dim
                : Zurari.Controls.ReportRowTone.Normal),
            OperationOutcome.Skipped => ("スキップ", Zurari.Controls.ReportRowTone.Dim),
            _ => ("失敗", Zurari.Controls.ReportRowTone.Error),
        };
        var undo = record.UndoFor(kind) switch
        {
            UndoAvailability.Available => Zurari.Controls.ReportUndoMark.Available,
            UndoAvailability.Unavailable => Zurari.Controls.ReportUndoMark.Unavailable,
            UndoAvailability.Reversed => Zurari.Controls.ReportUndoMark.Done,
            _ => Zurari.Controls.ReportUndoMark.NotApplicable,
        };
        return new Zurari.Controls.ReportRowItem(source, destination, result, undo, tone);
    }

    /// <summary>The highlighted row in full: where from and to, then what went wrong or why it cannot be undone.</summary>
    private static string ReportDetail(AppState state, OperationReport report, OperationRecord record)
    {
        var verb = report.IsUndo ? "やり直" : "取り消";
        var paths = (record.Source, record.Destination) switch
        {
            ({ } from, { } to) => $"{from} → {to}",
            ({ } from, null) => from,
            (null, { } to) => to,
            _ => string.Empty,
        };
        var why = record.Outcome switch
        {
            OperationOutcome.Failed => "失敗: " + (record.Reason ?? "理由不明"),
            OperationOutcome.Skipped => "スキップ: " + (record.Reason ?? "飛ばしました"),
            _ => record.UndoFor(report.Kind) switch
            {
                UndoAvailability.Unavailable u => $"{verb}せません: {u.Reason}",
                UndoAvailability.Available { Reversal: Reversal.Recycle } => "取り消すとごみ箱へ送ります",
                UndoAvailability.Available { Reversal: Reversal.MoveBack } when !report.IsUndo => "取り消すと元の場所へ戻します",
                UndoAvailability.Available => $"やり直すともう一度{(report.Kind == OperationKind.NewFolder ? "作り" : KindName(report.Kind) + "し")}ます",
                UndoAvailability.Reversed => $"{verb}し済みです",
                _ => "取り消しの対象外です",
            },
        };
        if (record.UndoFor(report.Kind) is UndoAvailability.Available)
        {
            if (Transition.ReversalRefusal(state, report) is { } notNow)
            {
                why = notNow;
            }
            else if (record.Refusal is { } refusal)
            {
                why += $"  (前回できなかった理由: {refusal})";
            }
        }

        return paths.Length == 0 ? why : paths + Environment.NewLine + why;
    }

    private static string NameOf(string path) =>
        System.IO.Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : path;

    /// <summary>Projects the path bar and status bar. Pure - see <see cref="StatusBarVm"/>.</summary>
    public static StatusBarVm ProjectStatusBar(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.Focused.FocusedColumnOrNull is not { } column)
        {
            return new StatusBarVm(string.Empty, string.Empty, TabPlace(state));
        }

        var summary = Summarize(state, column);
        var place = TabPlace(state);
        return new StatusBarVm(
            PathOf(state.Panes[^1]),
            HintsFor(state),
            place.Length > 0 ? $"{place} | {summary}" : summary,
            state.Panes.Length == 2 ? PathOf(state.Panes[0]) : null);
    }

    /// <summary>
    /// <c>タブ 2/3</c>: the current tab's place among them, for while the tab bar is hidden; empty
    /// while the bar is there to show it, and with one tab.
    /// </summary>
    private static string TabPlace(AppState state) =>
        state.TabBarHidden && state.TabCount > 1 ? $"タブ {state.ActiveTabIndex + 1}/{state.TabCount}" : string.Empty;

    /// <summary>One tab as a tab bar would list it.</summary>
    /// <param name="TabId">Which tab.</param>
    /// <param name="Main">The focused pane's folder name.</param>
    /// <param name="Rest">The other pane's folder name; empty unless split.</param>
    /// <param name="Tooltip">Full path; while split, one line per pane, ▲ the top one and ▼ the bottom one.</param>
    /// <param name="IsActive">The tab on screen.</param>
    /// <param name="IsSplit">It has two panes.</param>
    internal sealed record TabVm(TabId TabId, string Main, string Rest, string Tooltip, bool IsActive, bool IsSplit)
    {
        /// <summary>The whole name in one line: <c>Main | Rest</c> while split.</summary>
        public string Label => IsSplit ? $"{Main} | {Rest}" : Main;
    }

    /// <summary>Every tab in bar order. Pure - see <see cref="TabVm"/>.</summary>
    public static IReadOnlyList<TabVm> ProjectTabs(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var tabs = new TabVm[state.TabCount];
        var parked = 0;
        for (var i = 0; i < tabs.Length; i++)
        {
            var isActive = i == state.ActiveTabIndex;

            // The tab on screen is not among OtherTabs: its panes are the state's own.
            var tab = isActive
                ? new Workspace(state.ActiveTab, state.Panes, state.FocusedPane) { PendingJumps = state.LiveJumps }
                : state.OtherTabs[parked++];
            tabs[i] = ProjectTab(tab, isActive);
        }

        return tabs;
    }

    private static TabVm ProjectTab(Workspace tab, bool isActive)
    {
        if (tab.Panes.Length != 2)
        {
            var (name, path) = TabFolder(tab, 0);
            return new TabVm(tab.Id, name, string.Empty, path, isActive, IsSplit: false);
        }

        var top = TabFolder(tab, 0);
        var bottom = TabFolder(tab, 1);
        var (main, rest) = tab.FocusedPane == 0 ? (top.Name, bottom.Name) : (bottom.Name, top.Name);
        return new TabVm(tab.Id, main, rest, $"▲ {top.Path}\n▼ {bottom.Path}", isActive, IsSplit: true);
    }

    /// <summary>
    /// The folder pane <paramref name="index"/> of <paramref name="tab"/> stands for: its focused
    /// column's - or, while it is owed a jump, where that leads, not the drive list shown meanwhile.
    /// </summary>
    private static (string Name, string Path) TabFolder(Workspace tab, int index)
    {
        if (!tab.PendingJumps.IsEmpty && tab.PendingJumps[index] is { } jump)
        {
            return (LastPathSegment(jump.Folder), jump.Folder);
        }

        return tab.Panes[index].FocusedColumnOrNull?.Location switch
        {
            null => (string.Empty, string.Empty),
            Location.Drives => (ComputerLabel, ComputerLabel),
            Location.RecycleBin => (RecycleBinLabel, RecycleBinLabel),
            var other => other.FilesystemPath is { } path
                ? (LastPathSegment(path), path)
                : (string.Empty, string.Empty),
        };
    }

    private static string PathOf(Pane pane) => pane.FocusedColumnOrNull is { } column ? PathBarText(column) : string.Empty;

    private const string DrivesLabel = "ドライブ";

    private const string RecycleBinLabel = "ゴミ箱";

    /// <summary>What a tab showing the drive list is called.</summary>
    private const string ComputerLabel = "PC";

    /// <summary>
    /// The full path of what the cursor is on - the way a Finder path bar shows the selected item,
    /// not only the folder around it. Falls back to the column's own location on a section header
    /// or in an empty column.
    /// </summary>
    /// <remarks>
    /// A deleted file shows where it came from: inside the bin it has a meaningless name, and its
    /// original path is the only one a person recognises.
    /// </remarks>
    private static string PathBarText(Column column)
    {
        if (column.Cursor >= 0 && column.Cursor < column.Entries.Length)
        {
            var entry = column.Entries[column.Cursor];
            if (entry.Kind != EntryKind.Header)
            {
                if (entry.OriginalPath is { } original)
                {
                    return original;
                }

                if (entry.Target is Location.RecycleBin)
                {
                    return RecycleBinLabel;
                }

                if (column.PathOf(entry) is { } entryPath)
                {
                    return entryPath;
                }
            }
        }

        return column.Location switch
        {
            Location.RealDirectory directory => directory.Path,
            Location.Drives => DrivesLabel,
            Location.RecycleBin => RecycleBinLabel,
            var other => other.FilesystemPath ?? string.Empty,
        };
    }

    /// <summary>
    /// Keys worth knowing right now - not a reference card. Explorer's own keys (F2, Ctrl+C, Delete)
    /// are left out because they need no explaining: only what this app adds is shown, plus what an
    /// open mode changes.
    /// </summary>
    private static string HintsFor(AppState state)
    {
        // The same-name dialog has its own key line; nothing behind it takes keys.
        if (state.AskingJob is not null)
        {
            return string.Empty;
        }

        // Enter and Esc in a rename box are obvious, and nothing else applies while typing.
        if (state.Rename is not null)
        {
            return string.Empty;
        }

        if (state.Picker is { } picker)
        {
            var confirm = picker.Transfer is { } transfer ? (transfer.IsMove ? "移動" : "コピー") : "移動";
            return $"↑↓ 選択  Enter {confirm}  Esc 閉じる  (文字で絞り込み)";
        }

        if (state.Address is not null)
        {
            return "Enter 移動  Esc 取消  (フォルダー・ファイル・%変数%・相対パス)";
        }

        if (ProjectReversal(state) is { } question)
        {
            return question.Help;
        }

        if (state.ReportView is { } reportView)
        {
            return ReportHelp(state.ReportById(reportView.ReportId)?.IsUndo ?? false);
        }

        if (state.Focused.Search is not null)
        {
            return "↑↓ 前後の一致  Ctrl+R 正規表現  Enter 確定  Esc 取消";
        }

        if (state.Focused.Leap is not null)
        {
            return "→ / 入る  ← 戻る  ↑↓ 選択  Ctrl+K 最初へ  Ctrl+U 消去  Enter・F3 確定  Esc 取消";
        }

        if (state.InputMode == Core.InputMode.Sort)
        {
            var sort = state.Focused.View.Sort;
            var arrow = sort.Descending ? "↓" : "↑";
            var folders = sort.DirectoriesFirst ? "・フォルダ優先" : string.Empty;
            return $"並べ替え: {FieldLabel(sort.Mode)} {arrow}{folders}    "
                + "N 名前  E 拡張子  S サイズ  M 更新日時  D フォルダ優先  Shift+キー 降順  Esc 閉じる";
        }

        var hidden = state.Focused.View.ShowHidden ? "隠しファイル: 表示中" : "隠しファイル";
        var split = state.Panes.Length == 2
            ? "Tab 切替  c/m コピー/移動  o 同期  Shift+O 入替  Ctrl+W 閉じる"
            : "Ctrl+W 分割";
        return $"/ 検索  F3 Leap    b ピン  h 履歴  Ctrl+L アドレス  Shift+L 操作レポート    Shift+K フォルダー作成    S 並べ替え    Ctrl+Shift+. {hidden}    Ctrl+Shift+V プレビュー    Ctrl+D ピン留め    - 他のウィンドウへ送る    {split}";
    }

    /// <summary>The same-name dialog (7d), drawn by <see cref="Zurari.Controls.ConflictDialog"/>.</summary>
    /// <param name="Renaming">The 改名 box is open (otherwise the buttons).</param>
    /// <param name="Heading">First line: <c>コピー 12 件 同名 1/3: memo.txt</c> (no name while renaming).</param>
    /// <param name="SourceLine"><c>src : 2026-11-28 09:15  3.0 KB  D:\test\a</c>.</param>
    /// <param name="DestLine"><c>dest: …</c>, the same shape.</param>
    /// <param name="SourceName"><c>複写元名: memo.txt</c>, while renaming.</param>
    /// <param name="Text">The name typed so far, while renaming.</param>
    /// <param name="Error">Why the typed name was refused, while it is still the one typed.</param>
    /// <param name="Help">The dialog's key line.</param>
    internal sealed record ConflictVm(
        bool Renaming, string Heading, string SourceLine, string DestLine, string SourceName, string Text, string? Error, string Help);

    /// <summary>Projects the same-name dialog, or <c>null</c> when no job is asking.</summary>
    public static ConflictVm? ProjectConflict(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.AskingJob is not { Conflict: { } item } job)
        {
            return null;
        }

        var what = job.Kind == JobKind.Move ? "移動" : "コピー";
        var count = $"{what} {job.Sources.Length} 件 同名 {item.Index}/{item.Total}";
        if (state.ConflictRename is { } typing && typing.JobId == job.JobId)
        {
            var error = item.RenameError is { } refused && typing.Text == item.AttemptedName ? refused : null;
            return new ConflictVm(
                true, count, string.Empty, string.Empty, "複写元名: " + LastPathSegment(item.SourcePath), typing.Text, error,
                "Enter 決定   Esc 戻る");
        }

        var rest = item.Total - item.Index + 1;
        var help = rest > 1
            ? $"O / N / S: この 1 件   Shift+O / N / S: 残り {rest} 件すべて   R 改名   C・Esc 中止"
            : "O / N / S: この 1 件   R 改名   C・Esc 中止";
        return new ConflictVm(
            false,
            $"{count}: {item.Name}",
            ConflictSide("src ", item.SourceModified, item.SourceSize, item.SourcePath, item.IsDirectory, item.SourceModified > item.DestModified),
            ConflictSide("dest", item.DestModified, item.DestSize, item.DestPath, item.IsDirectory, item.DestModified > item.SourceModified),
            string.Empty,
            string.Empty,
            null,
            help);
    }

    private static string ConflictSide(string label, DateTime modified, long size, string path, bool isDirectory, bool newer)
    {
        var sizeText = isDirectory ? "フォルダー" : FormatBytes(size);
        var folder = System.IO.Path.GetDirectoryName(path) ?? path;
        var mark = newer ? "   (新しい)" : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture, $"{label}: {modified:yyyy-MM-dd HH:mm}  {sizeText,9}  {folder}{mark}");
    }

    /// <summary>How a task-panel log line is coloured.</summary>
    internal enum TaskLogTone
    {
        /// <summary>Done, nothing left out.</summary>
        Done,

        /// <summary>Done, but something was skipped.</summary>
        Partial,

        /// <summary>Something failed.</summary>
        Failed,
    }

    /// <summary>One log line of the task panel.</summary>
    /// <param name="Text"><c>14:32 移動 4 件 → D:\test\b  完了 (上書き 1, 失敗 1)</c>.</param>
    /// <param name="Tone">Its colour.</param>
    internal sealed record TaskLogLine(string Text, TaskLogTone Tone);

    /// <summary>
    /// The task panel's log (7d, after rwf's task panel): for each kept report, oldest first so the
    /// newest is at the bottom as a log grows, a line per item of a copy, move or delete saying what
    /// became of it (コピー / 上書き / 改名 a → b / スキップ / 失敗), then the report's summary with the counts.
    /// </summary>
    public static IReadOnlyList<TaskLogLine> ProjectTaskLog(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var lines = new List<TaskLogLine>(state.Reports.Length);
        for (var r = state.Reports.Length - 1; r >= 0; r--)
        {
            var report = state.Reports[r];
            int ok = 0, skipped = 0, failed = 0, overwrote = 0, renamed = 0;
            var time = report.FinishedAt.ToString("HH:mm", CultureInfo.InvariantCulture);
            var kind = ReportName(report);

            // Copy, move and delete name every item and what became of it; the summary comes last.
            var itemised = report.Kind is OperationKind.Copy or OperationKind.Move or OperationKind.Delete or OperationKind.Purge;
            foreach (var record in report.Records)
            {
                var (verb, tone, detail) = TaskLogItem(report, kind, record);
                switch (record.Outcome)
                {
                    case OperationOutcome.Ok:
                        ok++;
                        overwrote += record.Overwrote ? 1 : 0;
                        renamed += verb == "改名" ? 1 : 0;
                        skipped += record.SkippedInside;
                        break;
                    case OperationOutcome.Skipped:
                        skipped++;
                        break;
                    default:
                        failed++;
                        break;
                }

                if (itemised)
                {
                    lines.Add(new TaskLogLine($"{time}   {verb} {detail}", tone));
                }
            }

            var extras = new List<string>(4);
            if (overwrote > 0)
            {
                extras.Add($"上書き {overwrote}");
            }

            if (renamed > 0)
            {
                extras.Add($"改名 {renamed}");
            }

            if (skipped > 0)
            {
                extras.Add($"スキップ {skipped}");
            }

            if (failed > 0)
            {
                extras.Add($"失敗 {failed}");
            }

            var status = ok == 0 && failed > 0 ? "失敗" : "完了";
            var summary = extras.Count > 0 ? $" ({string.Join(", ", extras)})" : string.Empty;
            var summaryTone = failed > 0 ? TaskLogTone.Failed : skipped > 0 ? TaskLogTone.Partial : TaskLogTone.Done;
            lines.Add(new TaskLogLine($"{time} {kind}{TaskLogWhat(report)}  {status}{summary}", summaryTone));
        }

        return lines;
    }

    /// <summary>
    /// One item's log line: what was done (<c>コピー</c> / <c>上書き</c> / <c>改名</c> / <c>スキップ</c> /
    /// <c>失敗</c> …), its colour, and the name - with the new name for 改名, the reason for a skip or a
    /// failure, and how many were skipped inside a folder.
    /// </summary>
    private static (string Verb, TaskLogTone Tone, string Detail) TaskLogItem(OperationReport report, string kindName, OperationRecord record)
    {
        var kind = report.Kind;
        var name = LastPathSegment(record.Source ?? record.Destination ?? string.Empty);
        switch (record.Outcome)
        {
            case OperationOutcome.Skipped:
                return ("スキップ", TaskLogTone.Partial, record.Reason is { } why ? $"{name} — {why}" : name);
            case OperationOutcome.Failed:
                return ("失敗", TaskLogTone.Failed, record.Reason is { } reason ? $"{name} — {reason}" : name);
        }

        var inside = record.SkippedInside > 0 ? $" (中の {record.SkippedInside} 件はスキップ)" : string.Empty;
        var tone = record.SkippedInside > 0 ? TaskLogTone.Partial : TaskLogTone.Done;
        if (report.ReversalOf is not null)
        {
            return (!report.IsUndo ? "やり直し" : record.Destination is null ? "ごみ箱へ" : "戻す", tone, name);
        }

        var newName = record.Destination is { } to ? LastPathSegment(to) : name;
        if (kind is OperationKind.Copy or OperationKind.Move && !string.Equals(newName, name, StringComparison.OrdinalIgnoreCase))
        {
            return ("改名", tone, $"{name} → {newName}{inside}");
        }

        var verb = record.Overwrote ? "上書き" : kind == OperationKind.Delete ? "ごみ箱へ" : kindName;
        return (verb, tone, name + inside);
    }

    private static string TaskLogWhat(OperationReport report)
    {
        var first = report.Records[0];
        return report.Kind switch
        {
            _ when report.IsUndo && first.Destination is null => $" {report.Records.Length} 件 → ごみ箱",
            OperationKind.Delete => $" {report.Records.Length} 件 → ごみ箱",
            OperationKind.Purge => $" {report.Records.Length} 件",
            OperationKind.Rename => $" {LastPathSegment(first.Source ?? string.Empty)} → {LastPathSegment(first.Destination ?? string.Empty)}",
            OperationKind.NewFolder => $" {first.Destination}",
            _ => first.Destination is { } to
                ? $" {report.Records.Length} 件 → {System.IO.Path.GetDirectoryName(to) ?? to}"
                : $" {report.Records.Length} 件",
        };
    }

    private static string FieldLabel(SortMode mode) => mode switch
    {
        SortMode.Name => "名前",
        SortMode.Extension => "拡張子",
        SortMode.Size => "サイズ",
        SortMode.Modified => "更新日時",
        _ => string.Empty,
    };

    /// <summary>What used to follow the path on the one status line: count, marks, and any notice.</summary>
    private static string Summarize(AppState state, Column column)
    {
        var marked = 0;
        foreach (var entry in column.Entries)
        {
            if (entry.IsMarked)
            {
                marked++;
            }
        }

        var summary = $"{column.Entries.Length} 件";
        if (marked > 0)
        {
            summary += $" | マーク: {marked}";
        }

        // The notice is not here: it has its own line above the status bar, in red (see
        // MainWindow.RenderNotice), where it is seen without hunting for it.
        return summary;
    }
}
