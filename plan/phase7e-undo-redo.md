# Phase 7e — Undo / redo from operation reports

**Summary**: [phase7-dual-pane-and-search.md](phase7-dual-pane-and-search.md)
**Builds on**: [phase7d-operation-log.md](phase7d-operation-log.md) (reports and each row's reversal)
**Reference**: rwf 7.6 (`..\rwf\plan\7.6.operation_report_ui.md`, `7.6.transactional_rollback.md`,
`rwf-lib/src/job/undo_preflight.rs`)

## Goal

Undo the latest operation, all of it or the rows chosen, from the report window - after checking the
disk as it is now, and telling the user what can and cannot be undone before anything moves. The undo
is itself an operation with a report, whose last column reads Redo.

## Decisions

1. **Newest first, one operation after another** (LIFO, like an editor). `u` works on the newest
   operation that still has something to undo; once all of it is undone, the one before becomes the
   next. Older reports are view-only until then. 7d's "latest report only" would have allowed a single
   step: the undo's own report becomes the latest, and only its redo is left.
2. **Rows to undo**: Space ticks the row, **`a` ticks every row that can be undone** (user,
   2026-12-05), again to clear. Nothing ticked = the highlighted row. A ticked row has a check mark and
   the main window's marked colour (`#CCE8FF`). A row already undone reads 済 and cannot be ticked.
3. **Pre-flight** in Runtime before any change, reading the disk as it is now. A row is blocked when:

   | Reversal | Blocked |
   |---|---|
   | Move back (move, rename) | the item is gone; something is at the old place; the old folder is gone |
   | Recycle a copy | it is gone; a file in it was written or created after the copy (2 s allowed for coarse file times) |
   | Recycle a new folder | it is gone; it is not empty |
   | Redo of a copy or move | the source is gone; something is at the destination |

   None blocked: runs at once. Some blocked: a dialog over the window (the same-name dialog's look)
   says how many can and cannot, with each reason, and asks 続行(Y) / 中止(N). All blocked: 中止 only.
4. **Never overwrites.** A place that fills up between the check and the move fails that row; there is
   no same-name question in an undo.
5. **Undo is an operation**: progress in the task panel, cancellable, log lines, a line in
   operations.log, and a report (取り消し: 移動) on which `u` is a redo. A new ordinary operation ends
   the redo. Undo of a copy or a new folder goes to the recycle bin, as decided in 7d.
6. **Out**: restoring from the recycle bin (undo of a delete) - those rows stay ×; undo across
   restarts. Both could follow as their own steps.

## Architecture

```
u ─ Msg.ReportUndo ─> Transition ─ Effect.CheckReversals ─> Runtime (ReversalCheck)
                                                              │ Msg.ReversalsChecked(ready, blocked)
          blocked? ReportView.Confirm ─ Y ─┐                  v
                                           ├─> Effect.RunReversals ─> JobEngine   move back / copy again / make folder
          none ────────────────────────────┘                     └─> Shell       recycle (IFileOperation)
                                                 Msg.OperationFinished(kind, records, Undoes: report id)
```

One operation's reversals are all of one type, so each run goes to exactly one executor.

## Status

| | Item | Status | Commit |
|---|---|---|---|
| 7e.0 | This plan and the mock | `[x]` approved 2026-12-24 | (this commit) |
| 7e.1 | Core: rows ticked / undone, which report is next, redo reversals, Msgs, invariants, `GenMsg` | `[x]` | (this commit) |
| 7e.2 | Runtime: `ReversalCheck`; the job engine runs reversals without overwriting | `[x]` | (this commit) |
| 7e.3 | Shell: recycle as a reversal; effect routing | `[x]` | (this commit) |
| 7e.4 | Controls + App: check marks, 済, the confirm dialog, keys and hints | `[x]` | (this commit) |
| 7e.5 | E2E in a temporary folder: move, copy, rename, new folder - undo, redo, undo; two operations back | `[x]` | (this commit) |
| 7e.6 | Hands-on in the user's test folder; roadmap and summary | `[ ]` | |

# Records

- 2026-12-05: split out of 7d at the user's choice; `a` = select all undoable added by the user.
- 2026-12-24: planned in detail after 7d closed (0.7.1). Decision 1 changed from "latest report only".
- 2026-12-24: the user approved the plan and the mock; 7e.1 to 7e.5 implemented. Decided on the way:
  - A row that was refused or failed can be tried again but no longer holds up older operations,
    or one deleted file would block every undo before it.
  - The cap of 10 counts ordinary operations; undos and redos are kept beside them (40 in all).
  - Fixed a 7d mark: a folder copied into a same-named one was shown as undoable although the
    undo would have taken what was there before. It is × now (`OperationRecord.Merged`).
  - Between drives, an undo of a folder containing a link is refused rather than following it.
  - Not detected: a file with old times moved into a copied folder afterwards. It goes to the
    recycle bin with the folder, so it can be recovered.
  - Not tested on two real drives: the between-drives path is tested through a `\\?\` path.
