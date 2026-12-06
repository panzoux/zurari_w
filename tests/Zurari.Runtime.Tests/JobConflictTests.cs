using System.Collections.Concurrent;
using Zurari.Core;
using Zurari.Runtime;

namespace Zurari.Runtime.Tests;

/// <summary>
/// The same-name questions (7d, after rwf): one item at a time, an answer for the rest, 新しければ
/// 上書き and 改名 with its refusals.
/// </summary>
public sealed class JobConflictTests : IDisposable
{
    private readonly string root = TempDirectory.Create("zurari-conflict-tests");
    private readonly ConcurrentQueue<Msg> queue = new();

    public void Dispose() => TempDirectory.Delete(root);

    private string Make(string relative, string content, DateTime? modified = null)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (modified is { } when)
        {
            File.SetLastWriteTime(path, when);
        }

        return path;
    }

    private string Dest(string name) => Path.Combine(root, "dest", name);

    private T Wait<T>()
        where T : Msg
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (queue.TryDequeue(out var msg))
            {
                if (msg is T found)
                {
                    return found;
                }

                Assert.False(msg is Msg.JobFailed, $"The job failed: {msg}");
                continue;
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException($"No {typeof(T).Name} was posted within the timeout.");
    }

    private void AssertNoMoreQuestions()
    {
        Wait<Msg.JobCompleted>();
    }

    [Fact]
    public void Each_same_named_file_is_asked_about_on_its_own_with_both_sides()
    {
        var a = Make(@"src\a.txt", "new-a", new DateTime(2026, 11, 28, 9, 15, 0));
        var b = Make(@"src\b.txt", "new-b");
        Make(@"dest\a.txt", "old-a!", new DateTime(2026, 12, 1, 10, 2, 0));
        Make(@"dest\b.txt", "old-b");
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [a, b], Path.Combine(root, "dest")));

        var first = Wait<Msg.JobConflictAsked>().Item;
        Assert.Equal((1, 2, "a.txt"), (first.Index, first.Total, first.Name));
        Assert.Equal((a, 5L, new DateTime(2026, 11, 28, 9, 15, 0)), (first.SourcePath, first.SourceSize, first.SourceModified));
        Assert.Equal((Dest("a.txt"), 6L, new DateTime(2026, 12, 1, 10, 2, 0)), (first.DestPath, first.DestSize, first.DestModified));
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Skip));

        var second = Wait<Msg.JobConflictAsked>().Item;
        Assert.Equal((2, "b.txt"), (second.Index, second.Name));
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Overwrite));

        AssertNoMoreQuestions();
        Assert.Equal("old-a!", File.ReadAllText(Dest("a.txt")));
        Assert.Equal("new-b", File.ReadAllText(Dest("b.txt")));
    }

    [Fact]
    public void An_answer_for_the_rest_settles_every_later_item_without_asking()
    {
        var sources = new string[3];
        for (var i = 0; i < 3; i++)
        {
            sources[i] = Make($@"src\{i}.txt", "new");
            Make($@"dest\{i}.txt", "old");
        }

        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [.. sources], Path.Combine(root, "dest")));
        Wait<Msg.JobConflictAsked>();
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Overwrite, ToRest: true));

        AssertNoMoreQuestions();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("new", File.ReadAllText(Dest($"{i}.txt")));
        }
    }

    [Fact]
    public void Overwrite_if_newer_overwrites_only_older_destinations()
    {
        var older = new DateTime(2026, 1, 1, 0, 0, 0);
        var newer = new DateTime(2026, 6, 1, 0, 0, 0);
        var a = Make(@"src\a.txt", "new-a", newer);
        var b = Make(@"src\b.txt", "new-b", older);
        Make(@"dest\a.txt", "old-a", older);
        Make(@"dest\b.txt", "old-b", newer);
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, JobKind.Copy, [a, b], Path.Combine(root, "dest")));
        Wait<Msg.JobConflictAsked>();
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.OverwriteIfNewer, ToRest: true));

        AssertNoMoreQuestions();
        Assert.Equal("new-a", File.ReadAllText(Dest("a.txt")));
        Assert.Equal("old-b", File.ReadAllText(Dest("b.txt")));
    }

    [Theory]
    [InlineData(JobKind.Copy)]
    [InlineData(JobKind.Move)]
    public void Rename_puts_the_item_under_the_new_name_and_leaves_the_old_one(JobKind kind)
    {
        var a = Make(@"src\a.txt", "new");
        Make(@"dest\a.txt", "old");
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, kind, [a], Path.Combine(root, "dest")));
        Wait<Msg.JobConflictAsked>();
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Rename, NewName: "a (2).txt"));

        AssertNoMoreQuestions();
        Assert.Equal("old", File.ReadAllText(Dest("a.txt")));
        Assert.Equal("new", File.ReadAllText(Dest("a (2).txt")));
        Assert.Equal(kind == JobKind.Copy, File.Exists(a));
    }

    [Theory]
    [InlineData(JobKind.Copy, "b.txt", "新しい名で指定したファイル名がコピー先に存在します")]
    [InlineData(JobKind.Move, "b.txt", "新しい名で指定したファイル名が移動先に存在します")]
    [InlineData(JobKind.Copy, "A.TXT", "新しい名が複写元名と同じです")]
    [InlineData(JobKind.Copy, "a?.txt", "新しい名に使えない文字が含まれています")]
    public void A_name_that_cannot_be_used_is_asked_again_with_the_reason(JobKind kind, string name, string reason)
    {
        var a = Make(@"src\a.txt", "new");
        Make(@"dest\a.txt", "old");
        Make(@"dest\b.txt", "other");
        using var engine = new JobEngine(queue.Enqueue);
        engine.Submit(new Effect.RunFileJob(1, kind, [a], Path.Combine(root, "dest")));
        Wait<Msg.JobConflictAsked>();
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Rename, NewName: name));

        var again = Wait<Msg.JobConflictAsked>().Item;
        Assert.Equal((reason, name), (again.RenameError, again.AttemptedName));
        Assert.Equal(1, again.Index);
        engine.Submit(new Effect.ResolveJobConflict(1, ConflictDecision.Rename, NewName: "c.txt"));

        AssertNoMoreQuestions();
        Assert.Equal("new", File.ReadAllText(Dest("c.txt")));
        Assert.Equal("other", File.ReadAllText(Dest("b.txt")));
    }
}
