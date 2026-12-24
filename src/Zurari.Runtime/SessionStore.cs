using System.Collections.Immutable;
using System.Text.Json;
using Zurari.Core;

namespace Zurari.Runtime;

/// <summary>
/// Loads and saves the open tabs (<see cref="SessionSnapshot"/>) as <c>session.json</c>, beside
/// <c>settings.json</c>. A file of its own, so a damaged session cannot take the preferences with it.
/// Best effort on both ends, as <see cref="UserSettingsStore"/>: a missing or unreadable file loads
/// as nothing, and a failed save is dropped.
/// </summary>
public sealed class SessionStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private const string SessionFileName = "session.json";

    /// <summary>The layout written; a file with another one is not read.</summary>
    private const int CurrentVersion = 1;

    private readonly string? path;
    private readonly object gate = new();

    /// <summary>What this instance last wrote, so an unchanged session is not written again.</summary>
    private string? lastWritten;

    /// <summary>Creates a store over <paramref name="directory"/>, defaulting to <c>%APPDATA%\zurari_w</c>.</summary>
    public SessionStore(string? directory = null)
    {
        directory ??= UserSettingsStore.AppDataDirectory("zurari_w");
        path = directory is null ? null : Path.Combine(directory, SessionFileName);
    }

    /// <summary>
    /// The saved session, or <c>null</c> when there is none that would bring anything back. Indices
    /// and counts are as stored: <see cref="Msg.RestoreSession"/> brings them into range.
    /// </summary>
    public SessionSnapshot? Load()
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            if (!File.Exists(path)
                || JsonSerializer.Deserialize<SessionFile>(File.ReadAllText(path)) is not
                { Version: CurrentVersion, Tabs: { } storedTabs, ActiveTab: var activeTab })
            {
                return null;
            }

            var tabs = ImmutableArray.CreateBuilder<SessionTab>(storedTabs.Count);
            foreach (var tab in storedTabs)
            {
                var panes = ImmutableArray.CreateBuilder<SessionPane>();
                foreach (var pane in tab?.Panes ?? [])
                {
                    var folder = string.IsNullOrWhiteSpace(pane?.Folder) ? null : pane.Folder;
                    panes.Add(new SessionPane(
                        folder,
                        folder is null ? null : pane!.CursorName,
                        pane?.View is { } view ? WorkerRuntime.ReadViewOptions(view) : ViewOptions.Default));
                }

                // A tab with no panes is kept here so that ActiveTab still counts the same tabs.
                tabs.Add(new SessionTab(panes.ToImmutable(), tab?.FocusedPane ?? 0));
            }

            var session = new SessionSnapshot(tabs.ToImmutable(), activeTab);
            return session.IsUsable ? session : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes <paramref name="session"/>, replacing what was stored. Best effort.</summary>
    public void Save(SessionSnapshot session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (path is null)
        {
            return;
        }

        var tabs = new List<TabFile?>(session.Tabs.Length);
        foreach (var tab in session.Tabs)
        {
            var panes = new List<PaneFile?>(tab.Panes.Length);
            foreach (var pane in tab.Panes)
            {
                panes.Add(new PaneFile(pane.Folder, pane.CursorName, WorkerRuntime.WriteViewOptions(pane.View)));
            }

            tabs.Add(new TabFile(tab.FocusedPane, panes));
        }

        var text = JsonSerializer.Serialize(new SessionFile(CurrentVersion, session.ActiveTabIndex, tabs), Options);
        lock (gate)
        {
            if (string.Equals(text, lastWritten, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                // Written alongside and moved into place, so a half-written file never replaces a good one.
                var temp = path + ".tmp";
                File.WriteAllText(temp, text);
                File.Move(temp, path, overwrite: true);
                lastWritten = text;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Best effort; the next save tries again.
            }
        }
    }

    private sealed record SessionFile(int Version, int ActiveTab, List<TabFile?>? Tabs);

    private sealed record TabFile(int FocusedPane, List<PaneFile?>? Panes);

    private sealed record PaneFile(string? Folder, string? CursorName, PaneViewSettings? View);
}
