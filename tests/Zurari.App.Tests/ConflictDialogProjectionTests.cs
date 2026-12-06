using System.Windows.Input;
using Zurari.App;
using Zurari.Core;

namespace Zurari.App.Tests;

/// <summary>7d mock v3: the same-name dialog's keys and text, Alt+T, and the task panel's log.</summary>
public class ConflictDialogProjectionTests
{
    private static readonly ConflictItem Memo = new(
        1, 3, "memo.txt",
        @"D:\test\a\memo.txt", new DateTime(2026, 11, 28, 9, 15, 0), 3 * 1024,
        @"D:\test\b\memo.txt", new DateTime(2036, 12, 1, 10, 2, 0), 4 * 1024);

    private static AppState Asking(ConflictItem item, ConflictRenameState? rename = null) =>
        AppState.Initial with
        {
            Jobs = [new Job(7, JobKind.Copy, [.. Enumerable12()], @"D:\test\b", JobStatus.WaitingConflict, Conflict: item)],
            ConflictRename = rename,
        };

    private static string[] Enumerable12()
    {
        var paths = new string[12];
        for (var i = 0; i < paths.Length; i++)
        {
            paths[i] = $@"D:\test\a\{i}.txt";
        }

        return paths;
    }

    [Fact]
    public void The_letters_answer_for_this_item_and_with_Shift_for_the_rest()
    {
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Overwrite), KeyMap.ResolveConflictDialogKey(Key.O, ModifierKeys.None, 7));
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.OverwriteIfNewer), KeyMap.ResolveConflictDialogKey(Key.N, ModifierKeys.Alt, 7));
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Skip, ToRest: true), KeyMap.ResolveConflictDialogKey(Key.S, ModifierKeys.Shift, 7));
        Assert.Equal(new Msg.ConflictRenameBegin(), KeyMap.ResolveConflictDialogKey(Key.R, ModifierKeys.None, 7));
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Cancel), KeyMap.ResolveConflictDialogKey(Key.C, ModifierKeys.None, 7));
        Assert.Equal(new Msg.JobConflictResolved(7, ConflictDecision.Cancel), KeyMap.ResolveConflictDialogKey(Key.Escape, ModifierKeys.None, 7));

        // Anything else does nothing: the dialog is modal.
        Assert.Null(KeyMap.ResolveConflictDialogKey(Key.Down, ModifierKeys.None, 7));
        Assert.Null(KeyMap.ResolveConflictDialogKey(Key.O, ModifierKeys.Control, 7));
        Assert.Null(KeyMap.ResolveConflictDialogKey(Key.R, ModifierKeys.Shift, 7));
    }

    [Fact]
    public void In_the_rename_box_Enter_decides_and_Esc_goes_back()
    {
        Assert.Equal(new Msg.ConflictRenameEnd(Submit: true), KeyMap.ResolveConflictRenameKey(Key.Enter, ModifierKeys.None));
        Assert.Equal(new Msg.ConflictRenameEnd(Submit: false), KeyMap.ResolveConflictRenameKey(Key.Escape, ModifierKeys.None));
        Assert.Null(KeyMap.ResolveConflictRenameKey(Key.O, ModifierKeys.None));
    }

    [Fact]
    public void Alt_T_hides_and_shows_the_task_panel()
    {
        Assert.Equal(new Msg.ToggleTaskPanel(), KeyMap.ResolveNormal(Key.T, ModifierKeys.Alt, AppState.Initial));
    }

    [Fact]
    public void The_question_names_the_item_and_both_sides()
    {
        var vm = StateProjection.ProjectConflict(Asking(Memo))!;

        Assert.False(vm.Renaming);
        Assert.Equal("コピー 12 件 同名 1/3: memo.txt", vm.Heading);
        Assert.Equal(@"src : 2026-11-28 09:15     3.0 KB  D:\test\a", vm.SourceLine);
        Assert.Equal(@"dest: 2036-12-01 10:02     4.0 KB  D:\test\b   (新しい)", vm.DestLine);
        Assert.Contains("Shift+O / N / S: 残り 3 件すべて", vm.Help);
        Assert.Null(StateProjection.ProjectConflict(AppState.Initial));
    }

    [Fact]
    public void The_last_item_offers_no_answer_for_the_rest()
    {
        var vm = StateProjection.ProjectConflict(Asking(Memo with { Index = 3 }))!;

        Assert.DoesNotContain("Shift", vm.Help);
    }

    [Fact]
    public void Renaming_shows_the_source_name_and_the_box()
    {
        var vm = StateProjection.ProjectConflict(Asking(Memo, new ConflictRenameState(7, "memo2.txt")))!;

        Assert.True(vm.Renaming);
        Assert.Equal("コピー 12 件 同名 1/3", vm.Heading);
        Assert.Equal("複写元名: memo.txt", vm.SourceName);
        Assert.Equal("memo2.txt", vm.Text);
        Assert.Null(vm.Error);
    }

    [Fact]
    public void A_refusal_shows_until_the_name_is_changed()
    {
        var refused = Memo with { RenameError = "新しい名で指定したファイル名がコピー先に存在します", AttemptedName = "b.txt" };

        Assert.Equal(
            "新しい名で指定したファイル名がコピー先に存在します",
            StateProjection.ProjectConflict(Asking(refused, new ConflictRenameState(7, "b.txt")))!.Error);
        Assert.Null(StateProjection.ProjectConflict(Asking(refused, new ConflictRenameState(7, "b2.txt")))!.Error);
    }

    [Fact]
    public void While_a_job_asks_the_status_bar_offers_nothing_behind_the_dialog()
    {
        Assert.Equal(string.Empty, StateProjection.ProjectStatusBar(Asking(Memo)).Hints);
    }

    [Fact]
    public void The_task_log_has_a_line_per_report_newest_last_and_a_line_per_failure()
    {
        var state = AppState.Initial;
        state = Transition.Apply(state, new Msg.OperationFinished(
            OperationKind.Copy,
            new DateTime(2026, 12, 7, 14, 30, 0),
            [new OperationRecord(@"D:\test\a\x.txt", @"D:\test\b\x.txt", OperationOutcome.Ok)])).State;
        state = Transition.Apply(state, new Msg.OperationFinished(
            OperationKind.Move,
            new DateTime(2026, 12, 7, 14, 32, 0),
            [
                new OperationRecord(@"D:\test\a\y.txt", @"D:\test\b\y.txt", OperationOutcome.Ok, Overwrote: true),
                new OperationRecord(@"D:\test\a\z.txt", null, OperationOutcome.Failed, "アクセスが拒否されました"),
            ])).State;

        var log = StateProjection.ProjectTaskLog(state);

        // A log grows downwards: the newest at the bottom.
        Assert.Equal(3, log.Count);
        Assert.Equal(@"14:30 コピー 1 件 → D:\test\b  完了", log[0].Text);
        Assert.Equal(StateProjection.TaskLogTone.Done, log[0].Tone);
        Assert.Equal(@"14:32 移動 2 件 → D:\test\b  完了 (上書き 1, 失敗 1)", log[1].Text);
        Assert.Equal(StateProjection.TaskLogTone.Failed, log[1].Tone);
        Assert.Equal("14:32 移動 失敗: z.txt — アクセスが拒否されました", log[2].Text);
    }
}
