using Zurari.Core;

namespace Zurari.Runtime;

/// <summary>
/// Turns what was typed in the address bar or picked from a jump list into a folder that exists, in
/// its real letter case (7c, <see cref="Effect.ResolveJump"/>).
/// </summary>
/// <remarks>
/// The letter case matters because Core compares locations ordinally: <c>c:\users</c> typed by hand
/// would never match the <c>C:\Users</c> the listings report, so the chain a jump builds would not
/// line up with the rows its cursors should land on.
/// </remarks>
public static class JumpResolver
{
    /// <summary>The answer for <paramref name="effect"/>: <see cref="Msg.JumpResolved"/> or <see cref="Msg.JumpFailed"/>.</summary>
    public static Msg Resolve(Effect.ResolveJump effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        var notFound = new Msg.JumpFailed(effect.Pane, effect.Path, "見つかりません: " + effect.Path);

        string full;
        try
        {
            var text = ExpandHome(Environment.ExpandEnvironmentVariables(effect.Path.Trim().Trim('"').Trim()));
            if (text.Length == 0)
            {
                return notFound;
            }

            // "c:" or "c:foo" is relative to the process's own current folder on that drive, which
            // means nothing here: read it as the drive's root, the way the user means it.
            if (text.Length >= 2 && text[1] == ':' && char.IsAsciiLetter(text[0]) && !Path.IsPathFullyQualified(text))
            {
                text = text[..2] + Path.DirectorySeparatorChar + text[2..];
            }

            if (!Path.IsPathFullyQualified(text))
            {
                if (effect.BaseDirectory is not { } baseDirectory || !Path.IsPathRooted(baseDirectory))
                {
                    return notFound;
                }

                text = Path.Combine(baseDirectory, text);
            }

            full = Path.GetFullPath(text);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new Msg.JumpFailed(effect.Pane, effect.Path, "パスが正しくありません: " + effect.Path);
        }

        try
        {
            if (Directory.Exists(full))
            {
                // A hidden folder may have no row to put the cursor on, and another row must not
                // stand in for it: go into it instead.
                var select = effect.Select
                    && effect.Reveal is null
                    && (Path.GetDirectoryName(full) is null
                        || (File.GetAttributes(full) & (FileAttributes.Hidden | FileAttributes.System)) == 0);
                return new Msg.JumpResolved(effect.Pane, RealCase(full), effect.Reveal, select);
            }

            if (File.Exists(full) && Path.GetDirectoryName(full) is { } folder)
            {
                var real = RealCase(full);
                return new Msg.JumpResolved(effect.Pane, Path.GetDirectoryName(real) ?? RealCase(folder), Path.GetFileName(real));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new Msg.JumpFailed(effect.Pane, effect.Path, ex.Message);
        }

        return notFound;
    }

    /// <summary><c>~</c> alone or leading a path (<c>~\Documents</c>) is the user's profile folder.</summary>
    private static string ExpandHome(string text)
    {
        if (text.Length == 0 || text[0] != '~'
            || (text.Length > 1 && text[1] != Path.DirectorySeparatorChar && text[1] != Path.AltDirectorySeparatorChar))
        {
            return text;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length == 0 ? text : home + text[1..];
    }

    /// <summary>
    /// <paramref name="full"/> with every segment spelled as it is on disk and the drive letter upper
    /// case, trailing separators dropped (except the root's own). A segment that cannot be looked up
    /// - no permission to list its parent - is kept as typed.
    /// </summary>
    public static string RealCase(string full)
    {
        ArgumentNullException.ThrowIfNull(full);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root.Length >= 2 && root[1] == ':' ? char.ToUpperInvariant(root[0]) + root[1..] : root;
        var segments = full[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            current = Path.Combine(current, OnDisk(current, segment));
        }

        return current;
    }

    private static string OnDisk(string parent, string segment)
    {
        try
        {
            foreach (var found in new DirectoryInfo(parent).EnumerateFileSystemInfos(segment))
            {
                if (string.Equals(found.Name, segment, StringComparison.OrdinalIgnoreCase))
                {
                    return found.Name;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Not listable: the typed spelling is the best there is.
        }

        return segment;
    }
}
