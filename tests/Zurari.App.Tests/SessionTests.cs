using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.App.Tests;

/// <summary>What startup dispatches with a saved session, and when the open tabs are saved.</summary>
public class SessionTests
{
    private static readonly PaneId Top = new(0);

    private static SessionSnapshot Session() =>
        new([new SessionTab([new SessionPane(@"C:\a", null, ViewOptions.Default)], 0)], 0);

    [Fact]
    public void A_session_takes_the_place_of_the_view_refresh_and_split()
    {
        var settings = new UserSettings(SplitOpen: true, PreviewHidden: true, TabBarHidden: true);

        var msgs = SplitLayout.StartupMsgs(settings, Top, Session());

        Assert.Equal(3, msgs.Count);
        Assert.IsType<Msg.TogglePreview>(msgs[0]);
        Assert.IsType<Msg.ToggleTabBar>(msgs[1]);
        Assert.Equal(Session(), Assert.IsType<Msg.RestoreSession>(msgs[2]).Session);
    }

    [Fact]
    public void Without_a_usable_session_startup_is_as_before()
    {
        foreach (var session in (SessionSnapshot?[])[null, new SessionSnapshot([], 0)])
        {
            var msgs = SplitLayout.StartupMsgs(new UserSettings(SplitOpen: true), Top, session);

            Assert.Equal(3, msgs.Count);
            Assert.IsType<Msg.ViewRestored>(msgs[0]);
            Assert.IsType<Msg.Refresh>(msgs[1]);
            Assert.IsType<Msg.ToggleSplit>(msgs[2]);
        }
    }

    [Fact]
    public void With_the_setting_off_a_session_is_not_restored()
    {
        var msgs = SplitLayout.StartupMsgs(new UserSettings(RestoreSession: false), Top, Session());

        Assert.Equal(2, msgs.Count);
        Assert.IsType<Msg.ViewRestored>(msgs[0]);
        Assert.IsType<Msg.Refresh>(msgs[1]);
    }

    [Fact]
    public void Saving_a_session_goes_to_the_runtime() =>
        Assert.Equal(EffectTarget.Runtime, EffectRouting.For(new Effect.SaveSession(Session())));

    [Fact]
    public void Nothing_is_saved_before_the_restore()
    {
        var saving = new SessionSaving();

        Assert.False(saving.Changed(AppState.Initial));
        Assert.False(saving.Changed(Transition.Apply(AppState.Initial, new Msg.NewTab()).State));
        Assert.Null(saving.Save(AppState.Initial));
    }

    [Fact]
    public void A_change_of_folder_cursor_or_tab_is_noticed_once_and_others_are_not()
    {
        var state = AppState.SinglePane(
        [
            new Column(
                new Location.RealDirectory(@"C:\a"),
                [new Entry("x", EntryKind.File), new Entry("y", EntryKind.File)],
                Cursor: 0,
                Load: LoadState.Loaded),
        ]);
        var saving = new SessionSaving();
        saving.Arm(state);

        bool After(Msg msg)
        {
            state = Transition.Apply(state, msg).State;
            return saving.Changed(state);
        }

        Assert.False(After(new Msg.NoticeRaised("hello")));
        Assert.True(After(new Msg.CursorDown(state.Focused.FocusedRef)));
        Assert.False(saving.Changed(state));
        Assert.True(After(new Msg.NewTab()));
        Assert.True(After(new Msg.ActivateTabAt(0)));
        Assert.Equal(SessionSnapshot.From(state), saving.Save(state)?.Session);
    }
}
