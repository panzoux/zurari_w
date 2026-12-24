using Zurari.Core;

namespace Zurari.Runtime.Tests;

public sealed class JumpResolverTests : IDisposable
{
    private static readonly PaneId Pane = new(3);

    private readonly string root;

    public JumpResolverTests()
    {
        root = JumpResolver.RealCase(TempDirectory.Create("zurari-jump"));
        Directory.CreateDirectory(Path.Combine(root, "Alpha", "Beta"));
        File.WriteAllText(Path.Combine(root, "Alpha", "Note.TXT"), "x");
    }

    public void Dispose() => TempDirectory.Delete(root);

    private static Msg Resolve(string path, string? baseDirectory = null) =>
        JumpResolver.Resolve(new Effect.ResolveJump(Pane, path, baseDirectory));

    [Fact]
    public void A_folder_typed_in_the_wrong_case_comes_back_as_it_is_on_disk()
    {
        var typed = Path.Combine(root, "alpha", "BETA").ToLowerInvariant();

        var resolved = Assert.IsType<Msg.JumpResolved>(Resolve(typed));

        Assert.Equal(Pane, resolved.Pane);
        Assert.Equal(Path.Combine(root, "Alpha", "Beta"), resolved.Directory);
        Assert.Null(resolved.RevealName);
    }

    [Fact]
    public void A_file_resolves_to_its_folder_with_the_file_to_reveal()
    {
        // Asked to select: the answer says so, except for a hidden folder, which may have no row.
        var folder = Path.Combine(root, "Alpha");
        Assert.True(Assert.IsType<Msg.JumpResolved>(JumpResolver.Resolve(new Effect.ResolveJump(Pane, folder, null, Select: true))).Select);
        var hidden = Directory.CreateDirectory(Path.Combine(root, "Hidden"));
        hidden.Attributes |= FileAttributes.Hidden;
        Assert.False(Assert.IsType<Msg.JumpResolved>(JumpResolver.Resolve(new Effect.ResolveJump(Pane, hidden.FullName, null, Select: true))).Select);

        var resolved = Assert.IsType<Msg.JumpResolved>(Resolve(Path.Combine(root, "alpha", "note.txt")));

        Assert.Equal(Path.Combine(root, "Alpha"), resolved.Directory);
        Assert.Equal("Note.TXT", resolved.RevealName);
    }

    [Fact]
    public void An_asked_for_name_is_revealed_in_a_folder_but_not_over_a_file()
    {
        var folder = Path.Combine(root, "Alpha");
        var inFolder = Assert.IsType<Msg.JumpResolved>(
            JumpResolver.Resolve(new Effect.ResolveJump(Pane, folder, null, Select: true, Reveal: "Beta")));
        Assert.Equal((folder, "Beta", false), (inFolder.Directory, inFolder.RevealName, inFolder.Select));

        var file = Assert.IsType<Msg.JumpResolved>(
            JumpResolver.Resolve(new Effect.ResolveJump(Pane, Path.Combine(folder, "Note.TXT"), null, Reveal: "Beta")));
        Assert.Equal("Note.TXT", file.RevealName);
    }

    [Fact]
    public void Quotes_trailing_separators_and_a_relative_path_are_understood()
    {
        var quoted = Assert.IsType<Msg.JumpResolved>(Resolve("\"" + Path.Combine(root, "Alpha") + "\\\" "));
        Assert.Equal(Path.Combine(root, "Alpha"), quoted.Directory);

        var relative = Assert.IsType<Msg.JumpResolved>(Resolve(@"..\Alpha\Beta", Path.Combine(root, "Alpha")));
        Assert.Equal(Path.Combine(root, "Alpha", "Beta"), relative.Directory);
    }

    [Fact]
    public void Environment_variables_are_expanded()
    {
        Environment.SetEnvironmentVariable("ZURARI_JUMP_TEST", root);

        var resolved = Assert.IsType<Msg.JumpResolved>(Resolve(@"%ZURARI_JUMP_TEST%\Alpha"));

        Assert.Equal(Path.Combine(root, "Alpha"), resolved.Directory);
    }

    [Fact]
    public void A_drive_root_keeps_its_separator_and_an_upper_case_letter()
    {
        var drive = Path.GetPathRoot(root)!;

        var resolved = Assert.IsType<Msg.JumpResolved>(Resolve(drive.ToLowerInvariant()));

        Assert.Equal(drive.ToUpperInvariant(), resolved.Directory);
    }

    [Fact]
    public void A_bare_drive_is_its_root_not_the_process_folder_on_it()
    {
        var drive = Path.GetPathRoot(root)!;

        var bare = Assert.IsType<Msg.JumpResolved>(Resolve(drive[..2].ToLowerInvariant(), Path.Combine(root, "Alpha")));
        Assert.Equal(drive.ToUpperInvariant(), bare.Directory);

        // "c:Users\..." - drive-relative - is read from the root too.
        var driveRelative = Assert.IsType<Msg.JumpResolved>(Resolve(drive[..2] + root[drive.Length..]));
        Assert.Equal(root, driveRelative.Directory);
    }

    [Fact]
    public void A_tilde_is_the_user_profile()
    {
        var home = JumpResolver.RealCase(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        Assert.Equal(home, Assert.IsType<Msg.JumpResolved>(Resolve("~")).Directory);
        Assert.Equal(home, Assert.IsType<Msg.JumpResolved>(Resolve(@"~\")).Directory);
        Assert.IsType<Msg.JumpFailed>(Resolve("~no-such-user-folder"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("relative-without-base")]
    [InlineData("bad")]
    public void Anything_else_fails_carrying_the_path_as_asked(string kind)
    {
        var asked = kind switch
        {
            "missing" => Path.Combine(root, "nope"),
            "relative-without-base" => "Alpha",
            _ => "C:\\a<b>\0",
        };

        var failed = Assert.IsType<Msg.JumpFailed>(Resolve(asked));

        Assert.Equal(Pane, failed.Pane);
        Assert.Equal(asked, failed.Path);
        Assert.False(string.IsNullOrEmpty(failed.Error));
    }
}
