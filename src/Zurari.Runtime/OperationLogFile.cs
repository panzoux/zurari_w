using System.Globalization;
using System.Text;
using Zurari.Core;

namespace Zurari.Runtime;

/// <summary>
/// The lasting record of operations (7d): each <see cref="OperationReport"/> appended to
/// <c>%APPDATA%\zurari_w\operations.log</c>, one tab-separated line per row in zrr's format -
/// time, report id, operation, result, source, destination, message. Rotated to
/// <c>operations.log.1</c> past <see cref="MaxBytes"/>.
/// </summary>
/// <remarks>
/// Best effort, like zrr's: a log that cannot be written must never get in the way of the operation
/// it records, so every failure is swallowed. The reports in <see cref="AppState.Reports"/> are what
/// the window shows; this file is for later - grep, or reading after a restart.
/// </remarks>
public sealed class OperationLogFile
{
    /// <summary>Size past which the file is rotated (zrr's 10 MB).</summary>
    public const long MaxBytes = 10L * 1024 * 1024;

    private readonly string? directory;
    private readonly long maxBytes;
    private readonly object gate = new();

    /// <summary>A log in <paramref name="directory"/>, by default <c>%APPDATA%\zurari_w</c>.</summary>
    /// <param name="directory">Where the files go; tests pass a temporary folder.</param>
    /// <param name="maxBytes">Rotation size; tests pass a small one.</param>
    public OperationLogFile(string? directory = null, long maxBytes = MaxBytes)
    {
        this.directory = directory ?? DefaultDirectory();
        this.maxBytes = maxBytes;
    }

    /// <summary>The current log file, or <c>null</c> when there is nowhere to put it.</summary>
    public string? FilePath => directory is null ? null : Path.Combine(directory, "operations.log");

    /// <summary>Appends <paramref name="report"/>. Never throws for I/O.</summary>
    public void Append(OperationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (directory is null || FilePath is not { } path)
        {
            return;
        }

        var text = new StringBuilder();
        foreach (var record in report.Records)
        {
            text.Append(FormatLine(report, record)).Append("\r\n");
        }

        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                RotateIfNeeded(path);
                File.AppendAllText(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // The report is still in the window; only the lasting copy is lost.
            }
        }
    }

    /// <summary>One row as a line: zrr's columns, tabs and line breaks inside values made spaces.</summary>
    public static string FormatLine(OperationReport report, OperationRecord record)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(record);
        var message = record.Reason ?? string.Empty;
        if (record.SkippedInside > 0)
        {
            message = (message.Length == 0 ? string.Empty : message + "; ") + $"skipped inside: {record.SkippedInside}";
        }

        if (record.Overwrote)
        {
            message = (message.Length == 0 ? string.Empty : message + "; ") + "overwrote";
        }

        string[] fields =
        [
            report.FinishedAt.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
            report.Id.ToString(CultureInfo.InvariantCulture),
            (report.IsUndo ? "UNDO " : report.ReversalOf is null ? string.Empty : "REDO ") + OperationName(report.Kind),
            record.Outcome switch
            {
                OperationOutcome.Ok => "OK",
                OperationOutcome.Skipped => "SKIP",
                _ => "FAIL",
            },
            record.Source ?? string.Empty,
            record.Destination ?? string.Empty,
            message,
        ];
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i] = fields[i].Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        return string.Join('\t', fields);
    }

    private static string OperationName(OperationKind kind) => kind switch
    {
        OperationKind.Copy => "COPY",
        OperationKind.Move => "MOVE",
        OperationKind.Delete => "DELETE",
        OperationKind.Purge => "PURGE",
        OperationKind.Rename => "RENAME",
        _ => "MKDIR",
    };

    private void RotateIfNeeded(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < maxBytes)
        {
            return;
        }

        File.Move(path, path + ".1", overwrite: true);
    }

    private static string? DefaultDirectory()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return roaming.Length == 0 ? null : Path.Combine(roaming, "zurari_w");
    }
}
