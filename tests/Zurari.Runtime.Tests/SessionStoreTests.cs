using System.Text;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.Runtime.Tests;

public sealed class SessionStoreTests : IDisposable
{
    private static readonly ViewOptions Sizes = new(new SortOrder(SortMode.Size, true, false), true);

    private readonly string root = TempDirectory.Create("zurari-session");

    private string Stored => Path.Combine(root, "session.json");

    public void Dispose() => TempDirectory.Delete(root);

    private static SessionSnapshot Sample() => new(
        [
            new SessionTab([new SessionPane(@"C:\仕事", "a.txt", Sizes), new SessionPane(null, null, ViewOptions.Default)], 1),
            new SessionTab([new SessionPane(@"D:\", null, ViewOptions.Default)], 0),
        ],
        1);

    private SessionSnapshot? LoadOf(string json)
    {
        File.WriteAllText(Stored, json, Encoding.UTF8);
        return new SessionStore(root).Load();
    }

    [Fact]
    public void Save_then_Load_round_trips_the_session()
    {
        new SessionStore(root).Save(Sample());

        Assert.Equal(Sample(), new SessionStore(root).Load());
        Assert.False(File.Exists(Stored + ".tmp"));
        Assert.Contains("\"Size\"", File.ReadAllText(Stored), StringComparison.Ordinal);
    }

    [Fact]
    public void No_file_loads_as_nothing() => Assert.Null(new SessionStore(root).Load());

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Version":2,"ActiveTab":0,"Tabs":[{"FocusedPane":0,"Panes":[{}]}]}""")]
    [InlineData("""{"Version":1,"ActiveTab":0,"Tabs":null}""")]
    [InlineData("""{"Version":1,"ActiveTab":0,"Tabs":[]}""")]
    [InlineData("""{"Version":1,"ActiveTab":0,"Tabs":[null,{"Panes":null},{"Panes":[]}]}""")]
    [InlineData("""{"Version":1,"ActiveTab":"one","Tabs":[{"Panes":[{}]}]}""")]
    public void A_file_with_no_usable_session_loads_as_nothing(string json) => Assert.Null(LoadOf(json));

    [Fact]
    public void Damaged_fields_read_as_defaults()
    {
        var session = LoadOf(
            """
            {"Version":1,"Tabs":[null,{"Panes":[
                null,
                {"Folder":"  ","CursorName":"orphan","View":null},
                {"Folder":"C:\\a","View":{"SortMode":"99","ShowHidden":true}}
            ]}]}
            """);

        var drives = new SessionPane(null, null, ViewOptions.Default);
        Assert.NotNull(session);
        Assert.Equal(0, session.ActiveTabIndex);
        Assert.Equal(2, session.Tabs.Length);
        Assert.Empty(session.Tabs[0].Panes);
        Assert.Equal(
            [drives, drives, new SessionPane(@"C:\a", null, ViewOptions.Default with { ShowHidden = true })],
            session.Tabs[1].Panes);
    }

    [Fact]
    public void An_unchanged_session_is_not_written_again()
    {
        var store = new SessionStore(root);
        store.Save(Sample());
        File.WriteAllText(Stored, "marker");

        store.Save(Sample());
        Assert.Equal("marker", File.ReadAllText(Stored));

        store.Save(Sample() with { ActiveTabIndex = 0 });
        Assert.Equal(0, store.Load()?.ActiveTabIndex);
    }

    [Fact]
    public void A_save_that_cannot_be_written_is_dropped_and_tried_again()
    {
        // A directory where the file belongs.
        Directory.CreateDirectory(Stored);
        var store = new SessionStore(root);
        store.Save(Sample());

        Directory.Delete(Stored);
        store.Save(Sample());

        Assert.Equal(Sample(), store.Load());
    }

    [Fact]
    public void The_runtime_writes_it_beside_its_settings_and_before_Dispose_returns()
    {
        var runtime = new WorkerRuntime(_ => { }, settings: new UserSettingsStore(root));
        runtime.Submit(new Effect.SaveSession(Sample()));
        runtime.Dispose();

        Assert.Equal(Sample(), new SessionStore(root).Load());
    }

    [Fact]
    public void The_setting_is_off_only_when_written_so_and_survives_other_saves()
    {
        var settings = new UserSettingsStore(root);
        Assert.Null(settings.Load().RestoreSession);

        File.WriteAllText(Path.Combine(root, "settings.json"), """{"RestoreSession":false}""");
        settings.Update(s => s with { PreviewWidth = 200 });

        Assert.False(settings.Load().RestoreSession);
    }
}
