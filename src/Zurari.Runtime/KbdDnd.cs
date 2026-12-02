using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Zurari.Core;

namespace Zurari.Runtime;

/// <summary>
/// kbddnd (<c>..\kbddnd</c>, a separate exe): shows an overlay in which the user picks a window from
/// the keyboard, then drops the paths it was given on it. Run as its own process rather than ported:
/// it has its own window search, live previews and part/position selection, and improves on its own.
/// </summary>
/// <remarks>
/// <para>
/// The paths go through standard input (<c>/list:-</c>, UTF-8, one per line), never the command line,
/// which tops out at 32,767 characters - a few hundred marked files.
/// </para>
/// <para>
/// kbddnd starts its selection on the window after the one that launched it and gives the focus back
/// to it on Esc, so neither needs anything from here. Since 0.7.0 it reads a UTF-8
/// <c>dict\migemo-dict</c> (and still a CP932 one), so it may share this app's folder, cmigemo and
/// dictionary - as long as that dictionary is UTF-8: <see cref="Migemo.CMigemo"/> reads it as UTF-8
/// whatever it holds. Its own <c>kbddnd</c> subfolder is looked in first, so an old CP932 setup can
/// stay apart.
/// </para>
/// </remarks>
internal static class KbdDnd
{
    public const string ExeName = "kbddnd.exe";

    /// <summary>
    /// Where to look, in order: a <c>kbddnd</c> folder beside the exe, beside the exe itself, every
    /// folder on <paramref name="pathVariable"/>, then this user's kbddnd checkout.
    /// </summary>
    public static IReadOnlyList<string> CandidateFolders(string? pathVariable)
    {
        var folders = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "kbddnd"),
            AppContext.BaseDirectory,
        };
        foreach (var folder in (pathVariable ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            folders.Add(folder);
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        folders.Add(Path.Combine(profile, "source", "repos", "panzoux", "kbddnd"));
        return folders;
    }

    /// <summary>The first <see cref="ExeName"/> found in <paramref name="folders"/>, or <c>null</c>.</summary>
    public static string? Locate(IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                continue;
            }

            try
            {
                var exe = Path.Combine(folder, ExeName);
                if (File.Exists(exe))
                {
                    return exe;
                }
            }
            catch (ArgumentException)
            {
                // A PATH entry with characters no path may contain.
            }
        }

        return null;
    }

    /// <summary>
    /// What to tell the user once kbddnd has exited with <paramref name="exitCode"/> after being given
    /// <paramref name="count"/> paths: 0 sent, 1 error (kbddnd has already said why), 2 cancelled.
    /// </summary>
    public static Msg? OutcomeFor(int exitCode, int count) => exitCode switch
    {
        0 => new Msg.NoticeRaised($"{count} 件を送りました"),
        1 => new Msg.NoticeRaised("kbddnd がエラーで終了しました"),
        2 => null,
        _ => new Msg.NoticeRaised($"kbddnd が終了コード {exitCode} で終了しました"),
    };

    /// <summary>
    /// Starts <paramref name="exe"/> with <paramref name="arguments"/>, writes <paramref name="lines"/>
    /// to its standard input as UTF-8, and returns its exit code once it ends.
    /// </summary>
    /// <exception cref="Win32Exception">The exe could not be started.</exception>
    public static async Task<int> RunAsync(
        string exe, IReadOnlyList<string> arguments, IReadOnlyList<string> lines, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(lines);
        var start = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
            UseShellExecute = false,

            // kbddnd is a console program; without this a console window flashes up behind the overlay.
            CreateNoWindow = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new Win32Exception($"{exe} did not start.");
        try
        {
            using var input = process.StandardInput;
            foreach (var line in lines)
            {
                await input.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // It stopped reading - exited on bad arguments, say. Its exit code says what happened.
        }

        await process.WaitForExitAsync(token).ConfigureAwait(false);
        return process.ExitCode;
    }
}
