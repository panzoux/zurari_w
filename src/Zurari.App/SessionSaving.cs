using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// The decisions behind saving the open tabs (7f.6), apart from the window's timer. Nothing is saved
/// until <see cref="Arm"/>: before the restore, what is on screen is not what should be kept - and
/// with <c>RestoreSession</c> off it is never called.
/// </summary>
internal sealed class SessionSaving
{
    private AppState? seen;

    /// <summary>Starts saving, with <paramref name="state"/> as what there is so far.</summary>
    public void Arm(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        seen = state;
    }

    /// <summary>
    /// Whether something a <see cref="SessionSnapshot"/> is made of differs from the last call. By
    /// reference, as this runs on every render: a change that leaves the snapshot as it was may say
    /// yes, and then the store skips the write.
    /// </summary>
    public bool Changed(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (seen is not { } before)
        {
            return false;
        }

        seen = state;
        return state.Panes != before.Panes
            || state.OtherTabs != before.OtherTabs
            || state.LiveJumps != before.LiveJumps
            || state.FocusedPane != before.FocusedPane
            || state.ActiveTabIndex != before.ActiveTabIndex;
    }

    /// <summary>The effect that saves <paramref name="state"/>'s tabs, or <c>null</c> when not armed.</summary>
    public Effect.SaveSession? Save(AppState state) =>
        seen is null ? null : new Effect.SaveSession(SessionSnapshot.From(state));
}
