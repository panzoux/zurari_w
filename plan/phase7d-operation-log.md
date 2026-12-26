# Phase 7d — Operation reports (Shift+L)

**Summary**: [phase7-dual-pane-and-search.md](phase7-dual-pane-and-search.md)
**Design**: [spec, 操作ログ(7d)](../docs/superpowers/specs/2026-09-19-phase7-dual-pane-and-search-design.md)
**Reference**: rwf 7.6 Operation Report (`..\rwf\plan\7.6.operation_report_ui.md`,
`rwf-lib/src/model/operation_report.rs`); zrr `OperationLog` (`..\zurari\Program.cs`) for the file log
**Next**: [phase7e-undo-redo.md](phase7e-undo-redo.md) - undo / redo runs on the reports built here

## Goal

Every file operation leaves an **operation report**: one row per item, its result, and whether it
could be undone and how. Shift+L opens the recent reports in their own window; Enter goes to the
item. Each report is also appended to a TSV file, so the record outlives the session. No undo yet
(7e) - but the reverse action of every row is decided and shown here, so 7e only executes it.

## Architecture

```
JobEngine (copy / move) ──────┐
WorkerRuntime (rename, mkdir) ┼─ Msg.OperationFinished(kind, time, records) ─> Transition
ShellEffectExecutor (delete,  │      AppState.Reports (newest first, 10) ── Shift+L ── ReportView
  purge, shell drop) ─────────┘      Effect.AppendOperationLog(report) ─> Runtime: operations.log
```

## Decisions made while planning

1. **rwf's model, not zrr's flat log** (user, 2026-12-05). A report per operation; rows carry a
   result and an undo availability (✓ available / × not now, with a reason / - never).
2. **One row per top-level item** (a folder copied with 300 files is one row) - that is what undo
   reverses. Files skipped or overwritten inside it are counted on the row and block its undo.
3. **Undo availability is pure Core** (`OperationRecord.UndoFor`), from what the producer reports
   (outcome, skipped count, overwrote):

   | Operation | Reverse (7e) | × when |
   |---|---|---|
   | Copy | recycle the copy | anything skipped or overwritten |
   | Move (job or drop), Rename | move back | anything skipped or overwritten |
   | New folder | recycle it | - |
   | Delete to recycle bin | (restore from recycle bin) | always ×, for now: ごみ箱から戻してください |
   | Permanent delete | - | - |
   | Failed / skipped row | - | - |

   Undoing a copy or a new folder recycles it rather than deleting it outright (rwf deletes) - a
   wrong undo stays recoverable. Restoring from the recycle bin is a later step of its own.
4. **Core never writes and never reads a clock.** Producers stamp the time; Core keeps the last 10
   reports (`AppState.Reports`, newest first, ids from `NextReportId`) and emits
   `Effect.AppendOperationLog`; Runtime appends zrr's TSV lines to `%APPDATA%\zurari_w\operations.log`
   (rotate to `.1` at 10 MB, failures ignored). The window shows this session's reports only.
5. **Window**, not the 7c list picker (rows have columns and a detail line): reports on the left,
   rows on the right (元 / 先 / 結果 / 取消), the highlighted row's reason underneath, the keys on a line
   at the bottom. Shift+L opens it on the newest report with the rows focused. The two columns work like
   the main window's (user, after the first hands-on round): ← / → move the keys between the reports
   and the rows (the focused one framed in the accent colour), ↑↓ move within it, Enter on a report
   goes into it, Enter on a row jumps to its destination (its source when there is none) with the file
   under the cursor via 7c's `ResolveJump`; Esc or Shift+L closes.
   Nothing to show: notice 操作レポートはまだありません.
6. **Opened by key only**, never automatically after an operation (rwf decided the same: it would get
   in the way of the next operation).

## Status

1550 tests, `scripts/check.ps1` green.

| | Item | Status | Commit |
|---|---|---|---|
| 7d.0 | This plan (rwf model; undo split to 7e) | `[x]` user approved 2026-12-05 | `85782bb` |
| 7d.1 | Core: report model, `UndoFor`, `Reports`, `ReportView`, Msgs, log effect | `[x]` | `85782bb` |
| 7d.2 | Runtime: job engine / rename / mkdir report; operations.log | `[x]` | `85782bb` |
| 7d.3 | Shell: delete, purge and drop report; App wiring | `[x]` | `85782bb` |
| 7d.4 | Controls + App: report window, Shift+L, hints | `[x]` | `85782bb` |
| 7d.5 | Manual verification (in the user's test folder); roadmap/summary/spec | `[x]` hands-on OK 2026-12-24 (0.7.1) | `a79539b` |
| 7d.6 | Round 2 bugs: Ctrl+W lower pane gets the whole chain (drives, parents, cursor); `m` says 移動先 | `[x]` | `10769ec` |
| 7d.7 | Report window: the main window's cursor colors - pale blue `#B3D3F2` in the column with the keys, grey `#E0E0E0` in the other; no frame | `[x]` | `10769ec` |
| 7d.8 | Same-name dialog (modal, like the history list), one item at a time (rwf): src / dest date, size, folder; 上書き(O) / 新しければ上書き(N) / スキップ(S) / 改名(R) / キャンセル(C), Shift = this and the rest; rename in its own dialog (複写元名 / 新しい名) | `[x]` | `10769ec` |
| 7d.9 | Bottom task panel replaces the job strip (rwf): running jobs with progress (copy, move, delete), finished ones close by themselves and stay as coloured log lines; Alt+T shows / hides it | `[~]` copy / move done; delete's progress line open (see 2026-12-07) | `10769ec` |

---

# Conventions for every task

Same as [phase7a-screen-split.md](phase7a-screen-split.md#conventions-for-every-task): done = tests pass
and `scripts/check.ps1` green; new Msgs go into `GenMsg`; no LINQ.

# Task 7d.1 — Core

- [x] `OperationKind` (Copy, Move, Delete, Purge, Rename, NewFolder), `OperationOutcome` (Ok, Skipped,
      Failed), `OperationRecord(Source, Destination, Outcome, Reason, SkippedInside, Overwrote)`,
      `Reversal` (MoveBack, Recycle), `UndoAvailability`, `OperationReport(Id, Kind, FinishedAt, Records)`.
- [x] `OperationRecord.UndoFor(kind)` per decision 3.
- [x] `Msg.OperationFinished` → prepend to `Reports` (cap 10), `AppendOperationLog`; empty records ignored.
- [x] `ReportView(Pane, ReportId, Cursor)`; `Msg.OpenReports` / `ReportStep` / `ReportSwitch` /
      `ReportConfirm` / `CloseReports`. Overlays exclusive with picker / address / modes.
- [x] Invariants: reports ≤ 10, ids unique and descending; view names a live report, pane and row.

# Task 7d.2 — Runtime

- [x] `JobEngine`: per top-level source, copied / skipped / overwrote; failure or cancel marks the item
      in progress Failed (reason) and the rest Skipped (中止). Posted before the job's own completion Msg.
- [x] Rename reports one row (an I/O failure too); a new folder reports one row when made.
- [x] `OperationLogFile`: TSV append, rotate, silent failure, directory injectable for tests.

# Task 7d.3 — Shell + wiring

- [x] Delete / purge: one row per target with the batch's result; drop copy / move: one row per path.
- [x] `EffectRouting`: `AppendOperationLog` → Runtime.

# Task 7d.4 — Controls + App

- [x] `OperationReportView` control (Controls, no Core): report list, row grid, detail line.
- [x] Projection, Shift+L in `KeyMap`, report-window keys, hint `Shift+L 操作レポート`.

# Task 7d.5 — Manual verification and documents

- [x] Hands-on in the user's test folder: copy, move (same / other volume), a skip, overwrite, delete,
      Shift+Delete, rename, new folder, a drop - each shows a report with the right ✓ / × / -;
      Enter jumps; operations.log has the lines.
- [x] Roadmap, phase-7 summary, spec updated.

---

# Records

- 2026-12-05: first draft (zrr flat log in the 7c picker) replaced after reviewing rwf's 7.6 Operation
  Report: the user chose rwf's model with undo split into 7e. Mockups of both shown before deciding.
- 2026-12-05: 7d.1-7d.4 implemented. New: `OperationReport.cs`, `Transition.Reports.cs` (Core),
  `OperationLogFile.cs` (Runtime), `OperationReportView.cs` (Controls), `MainWindow.Reports.cs` (App).
  Choices made in code: the job engine keeps a per-top-level tally (`ItemTally`); a job cancelled at
  the conflict prompt, before anything moved, has no report; a rename refused because the name is taken
  is not an operation (nothing was tried) and is not reported, an I/O failure is. A shell drop cannot say
  what its own dialog chose, so a name already taken at the destination counts as `Overwrote` (undo ×),
  and the reason text says 上書き・両方残す. Tests only assert the window's lists and keys, not pixels.
  `scripts/check.ps1` could not run while the user's Zurari.App held the build output; the suite was
  run into a scratch artifacts folder (Core 560, Runtime 227, Controls 124, App 251, Shell 59,
  Gallery 21, Arch 7), and check.ps1 runs at commit.
- 2026-12-05: first hands-on round by the user. (1) The job strip's "same name exists" prompt and the
  finished job's × could only be clicked: now Alt + the underlined letter answers it, the Windows
  accelerator convention - Alt+O 上書き(O), Alt+S スキップ(S), Alt+C 中止(C) - and Alt+X closes the first
  finished job (button 閉じる(X)); the status bar says so. Alt, not the bare letter, so that `o`
  sync, `s` sort and Esc keep their meaning while a job waits (user: do not override normal keys). (2) The report window moved between reports with
  Shift+↑↓, unlike the main window: now ← / → switch columns and ↑↓ move in the focused one
  (`Msg.ReportMove`, `Msg.ReportFocus`, `ReportViewState.OnReports`), with a key line at the window's
  bottom.
- 2026-12-06: second hands-on round by the user (the (4) design below was replaced on 2026-12-07).
  (1) Ctrl+W at `D:\test` opened the lower pane on that one folder - no drive list or parents to go
  back to. Now the new pane copies the focused pane's columns up to the focus, cursors included (as `o`
  does; marks and a Leap filter are not copied), and the cursor's folder opens beside it as usual.
  (2) `m` into the folder it came from said コピー先が…; the notice now names the operation (移動先 /
  コピー先), and so does the destination picker's empty notice.
  (3) Report window: the user meant the main window's cursor - blue on the focused column's row - not
  only the frame; the grey highlight showed in both columns. Plan (7d.7): the column with the keys
  shows its cursor row as the main window's focused cursor (`#B3D3F2`, normal text), the other as
  its weak cursor (`#E0E0E0`) - the same values as `Themes/Generic.xaml`, not new ones; the frame
  stays. The first mock invented a solid blue with white text and was rejected; the second copies
  Generic.xaml.
  (4) Job strip (7d.8), mock shown before the change: キャンセル(C) at the prompt removes the row (the
  intent is clear; nothing was copied, so there is no report either); same-name items are asked one
  at a time, as in rwf (`rwf-bin/src/ui/dialog/file_conflict.rs`: Enter = this one, Shift+Enter =
  the rest): Alt+O / Alt+S answer for this item, Alt+Shift+O / Alt+Shift+S for it and every one after
  it; 改名(R) types this item's new name in the row (prefilled `name (2).ext`), then the next is asked
  (the first mock numbered them all at once - rejected); this needs the job engine to ask per item
  instead of once per job; while a job waits on the prompt, every other file operation in this
  window is refused
  with a notice (a third row's キャンセル could not be pressed, and Alt+X had no visible target); only
  the top finished row shows 閉じる(X) and takes Alt+X.
- 2026-12-07: third mock, after the user's review of the second. Report window: no frame, only the
  main window's cursor colours. The same-name question leaves the job strip and becomes a modal
  dialog, like the history list: having to refuse other file operations while a question waited in
  the strip showed the strip was the wrong place for questions. The dialog shows each same-name item
  with both sides' date, size and folder (file info is what the decision rests on) and adds
  新しければ上書き (rwf's Overwrite if New); in a dialog the plain letters are the keys (O / N / S / R /
  C, Shift for the rest; nothing behind the dialog takes keys, so Alt is not needed); rename is a
  second dialog showing 複写元名 and an empty 新しい名 box. The bottom of the window becomes rwf's task
  panel (`rwf-bin/src/ui/task_panel.rs`): one line per running job rewritten in place with its
  progress, and, when it ends, a coloured log line (green done, amber done with skips, red failed);
  finished jobs close by themselves, so 閉じる / Alt+X go; Alt+T (rwf's key) shows and hides it. Open
  for implementation: delete runs through the shell today, so its progress line needs the shell's
  progress reported back.
- 2026-12-07: third mock implemented (user's OK). The job engine asks per item
  (`Msg.JobConflictAsked` with a `ConflictItem`; `Effect.ResolveJobConflict` carries `ToRest` and
  `NewName`) and settles the rest without asking; a refused new name comes back with the reason
  (入力なし / 使えない文字 / 複写元名と同じ / 新しい名で指定したファイル名がコピー先(移動先)に存在します)
  and the box reopens with what was typed. The dialog takes every key while open (no Alt needed);
  a click with Shift held answers for the rest too. Finished, failed and cancelled jobs leave the panel
  at once (a failure also raises a notice); the report is the log line. Sizes use the window's usual
  format (`3.0 KB`). Still open: delete's progress line (shell-driven), left for 7d.9.
- 2026-12-07: hands-on: the log grew upwards (newest first). Now it reads like a log: oldest at the
  top, newest at the bottom, the running jobs under it, and the panel follows the bottom.
- 2026-12-07: hands-on: a two-file copy said only "2 件 … 完了" - no word on what was copied or how.
  The log now has a line per item of a copy, move or delete (コピー x / 上書き y / 改名 w → w (2) /
  スキップ v — reason / 失敗 z — reason / a folder's skips inside), then the summary with the counts
  (改名 counted too). Items are the selected top-level items; same-name files inside a copied folder
  show as the folder's "中の n 件はスキップ" / 上書き, not one by one.
- 2026-12-12: hands-on: "cannot create a folder". It existed only as Ctrl+Shift+N, shown nowhere on
  screen, and always in the column's own folder. Shift+K (rwf's key) now makes one where the cursor is
  (`Msg.CreateFolderAtCursor`): inside the folder or drive under the cursor, else in the column's
  folder; refused in the recycle bin. The status bar lists it. The cursor lands on the new folder, so
  F2 names it. Ctrl+Shift+N stays as it was. In sort mode Shift+K only closes the mode.
- 2026-12-12: hands-on: `c` / `m` from `D:\a\b` with the other pane on `D:\a\c` was refused as the same
  folder. The folder under the other cursor was already the destination (7a.8), but "the other cursor"
  is its focused column's: after ← that is `D:\` on `a`, while the column beside it still shows `c`,
  and an unfocused pane draws all its cursors in the same grey. Now, when the sources are already in
  the destination, the folder under the next column's cursor is used instead; if that is a source, a
  file or nothing, the refusal stays. A transfer that was already possible goes where it did. Open:
  an unfocused pane does not show which column is its focused one.
- 2026-12-23: the open point above, after a mock (user chose A+B). In an unfocused pane the focused
  column's header is grey (`#E0E0E0`, the weak cursor's), and the row `c` / `m` would go into has a blue
  frame (`#3A86E0`, the file-drag target's). The frame follows the real destination, not the focused
  column, so it sits on the next column's row in the case above; no frame when the destination is a
  column's own folder or the transfer would be refused. Keys and screen share one rule
  (`Transition.CurrentTransferDestination`).
- 2026-12-23: hands-on: no blue frame with the other pane's cursor on a drive. `c` / `m` refused the
  drive list there; the drive or favorite under the cursor is now the destination, so it is framed
  too. The bin row, deleted folders and section headers are still refused.
- 2026-12-23: hands-on: dragging one pane's preview splitter resized the other pane's preview only on
  release; it now follows at every step (stored once, at the end). Ctrl+Shift+V hides / shows the
  preview in both panes, is remembered, and while hidden nothing is loaded for it.
- 2026-12-23: hands-on: the wide gap between the panes held nothing (two 8px margins and the 6px
  splitter). It now has the top pane's path; the path bar at the bottom is the bottom pane's while
  split (it used to follow the focus). A click on either turns it into a text box, all selected:
  Ctrl+C copies, Enter puts the cursor on what was typed. On, not into: a folder typed in the other
  pane is then its path, its framed row and where `c` / `m` go. A hidden folder, or a root with no
  row, is entered instead. Ctrl+L still goes into the folder.
- 2026-12-24: the user built `a79539b`, checked it hands-on and closed the round as 0.7.1. Left open:
  delete has no progress line in the task panel (7d.9). Next: 7e.
