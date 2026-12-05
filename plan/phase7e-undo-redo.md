# Phase 7e — Undo / redo from operation reports

**Summary**: [phase7-dual-pane-and-search.md](phase7-dual-pane-and-search.md)
**Builds on**: [phase7d-operation-log.md](phase7d-operation-log.md) (reports and each row's reversal)
**Reference**: rwf 7.6 (`..\rwf\plan\7.6.operation_report_ui.md`, `7.6.transactional_rollback.md`,
`rwf-lib/src/job/undo_preflight.rs`)

## Goal

Undo the latest operation, all of it or the rows chosen, from the report window - after checking the
disk as it is now, and telling the user what can and cannot be undone before anything moves. The undo
is itself an operation with a report, whose last column reads Redo.

## Decisions (from 7d's planning; refine when 7e starts)

1. **Latest report only** (LIFO, like an editor and rwf `916a80d`); older reports are view-only.
2. **Rows to undo**: Space toggles the row, **`a` ticks every row that can be undone** (✓) - user,
   2026-12-05. Nothing ticked = the highlighted row. `u` undoes (or redoes, on an undo report).
3. **Pre-flight** in Runtime before any change: source still there, destination free, parent exists.
   Some blocked → "n 件を戻せます / m 件は戻せません (理由)" with 続行 / 中止; none blocked → runs at once.
4. **Runs as a job** (progress in the job strip, cancellable); produces a report with `IsUndo`, whose
   rows carry the redo. Undo → redo → undo… repeats without limit.
5. Recycle-bin restore (undo of a delete) stays out unless done as its own step; until then those
   rows stay ×.

## Status

| | Item | Status | Commit |
|---|---|---|---|
| 7e.0 | Plan (detailed when 7e starts) | `[ ]` | |

# Records

- 2026-12-05: split out of 7d at the user's choice; `a` = select all undoable added by the user.
