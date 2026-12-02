using System.Text;
using Zurari.Core;
using Zurari.Runtime;
using Zurari.TestSupport;

namespace Zurari.Runtime.Tests;

/// <summary>Finding kbddnd, handing it the paths, and what its exit code means.</summary>
public class KbdDndTests
{
    [Fact]
    public void Locate_takes_the_first_folder_that_has_the_exe()
    {
        var root = TempDirectory.Create("zurari-kbddnd");
        try
        {
            var empty = Directory.CreateDirectory(Path.Combine(root, "empty")).FullName;
            var first = Directory.CreateDirectory(Path.Combine(root, "first")).FullName;
            var second = Directory.CreateDirectory(Path.Combine(root, "second")).FullName;
            File.WriteAllBytes(Path.Combine(first, KbdDnd.ExeName), []);
            File.WriteAllBytes(Path.Combine(second, KbdDnd.ExeName), []);

            Assert.Equal(
                Path.Combine(first, KbdDnd.ExeName),
                KbdDnd.Locate([empty, Path.Combine(root, "missing"), "", first, second]));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void Locate_returns_null_when_no_folder_has_it()
    {
        var root = TempDirectory.Create("zurari-kbddnd");
        try
        {
            Assert.Null(KbdDnd.Locate([root, "", "<>|"]));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void Candidates_look_beside_the_app_before_the_path()
    {
        var folders = KbdDnd.CandidateFolders(@"C:\a;;C:\b");

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "kbddnd"), folders[0]);
        Assert.Equal(AppContext.BaseDirectory, folders[1]);
        Assert.Equal(@"C:\a", folders[2]);
        Assert.Equal(@"C:\b", folders[3]);
    }

    [Fact]
    public void Sent_reports_how_many_went()
    {
        Assert.Equal(new Msg.NoticeRaised("3 件を送りました"), KbdDnd.OutcomeFor(0, 3));
    }

    [Fact]
    public void Cancelling_says_nothing()
    {
        Assert.Null(KbdDnd.OutcomeFor(2, 3));
    }

    [Fact]
    public void An_error_is_reported()
    {
        Assert.Equal(new Msg.NoticeRaised("kbddnd がエラーで終了しました"), KbdDnd.OutcomeFor(1, 3));
        Assert.Equal(new Msg.NoticeRaised("kbddnd が終了コード 9 で終了しました"), KbdDnd.OutcomeFor(9, 3));
    }

    /// <summary>
    /// The paths go through standard input as UTF-8 lines (kbddnd's <c>/list:-</c>), so neither the
    /// 32,767-character command line nor quoting limits them. cmd stands in for kbddnd: it copies its
    /// input to a file byte for byte and exits with a code of our choosing.
    /// </summary>
    [Fact]
    public async Task Run_writes_the_paths_to_standard_input_and_returns_the_exit_code()
    {
        var root = TempDirectory.Create("zurari-kbddnd");
        try
        {
            var captured = Path.Combine(root, "stdin.txt");
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            string[] paths = [@"C:\here\日本語 名前.txt", @"C:\here\sub"];

            var code = await KbdDnd.RunAsync(
                cmd, ["/d", "/c", "findstr", ".", ">", captured, "&", "exit", "/b", "2"], paths, CancellationToken.None);

            Assert.Equal(2, code);
            Assert.Equal(
                Encoding.UTF8.GetBytes("C:\\here\\日本語 名前.txt\r\nC:\\here\\sub\r\n"),
                await File.ReadAllBytesAsync(captured));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }
}
