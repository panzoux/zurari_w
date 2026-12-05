# Phase 7c — Jump lists Implementation Plan

**Goal:** zrr's ways of getting somewhere without walking there: `b` lists the pinned places, `h` lists
the folders visited this session, Ctrl+L turns the path bar into an address bar, and `c` / `m` with one
pane open ask where to copy or move to (pins, then history) instead of refusing.

**Architecture:** History, the open picker and the address being typed are Core state (`AppState.History`,
`AppState.Picker`, `AppState.Address`). Nothing is read from disk to fill a picker: the pins are the rows
the drive pane already lists, and the history is recorded by Core as focus moves. Going to a typed or
picked path is the one thing that needs I/O - does it exist, what is its real letter case, is it a file -
so Core asks with `Effect.ResolveJump` and builds the column chain when `Msg.JumpResolved` comes back.
The picker is one generic control in Zurari.Controls (`ListPicker`), filtered with the same `NameQuery`
as `/` search, migemo included.

**Tech Stack:** C# 12 / .NET 8, WPF, xunit + CsCheck, BannedApiAnalyzers, `scripts/check.ps1`.

**Design:** [2026-09-19-phase7-dual-pane-and-search-design.md](../docs/superpowers/specs/2026-09-19-phase7-dual-pane-and-search-design.md), section "ジャンプ一覧(7c)".
**Summary plan:** [phase7-dual-pane-and-search.md](phase7-dual-pane-and-search.md)
**Branch:** `main` (7a and 7b are merged; kanban #16).

---

# Status

1220 tests, `scripts/check.ps1` green.

<sub>The test count is written by `scripts/status.ps1`; do not edit it by hand. Write `(this commit)`
in a row's commit cell (no backticks) and `status.ps1` fills in the hash after the commit lands.</sub>

| | Item | Status | Commit |
|---|---|---|---|
| 7c.0 | This plan | `[x]` | `061ea2c` |
| 7c.1 | Core: history, picker, address bar, `JumpResolved` chain, destination picker | `[x]` | `061ea2c` |
| 7c.2 | Runtime: `ResolveJump` (exists, real case, file → its folder) | `[x]` | `061ea2c` |
| 7c.3 | Controls + App: `ListPicker` overlay, address bar in the mode bar, keys, hints | `[x]` | `061ea2c` |
| 7c.4 | Manual verification; roadmap/summary/spec updated | `[x]` hands-on OK 2026-12-05 (after fixes `9d99fd3`) | `769f565` |

---

# Conventions for every task

Same as [phase7a-screen-split.md](phase7a-screen-split.md#conventions-for-every-task): done = tests pass
AND `pwsh scripts/check.ps1` prints `ALL CHECKS GREEN`; never `--no-verify`; `plan/*.md` are CRLF;
no LINQ; every new `Msg` goes into `GenMsg`.

## Decisions made while planning (not in the design; recorded here)

1. **A bookmark is a row of the drive pane's お気に入り / ネットワーク sections**, read from a
   drive list on screen - the focused pane's, else the other pane's, since a pane opened by Ctrl+W
   starts at a folder rather than the drive list (`AllEntries`, so a collapsed section still counts). That is the known
   folders plus everything pinned with Ctrl+B / Ctrl+D - exactly what the pane shows as places, so there
   is still one concept, and no Effect is needed to open the picker. Drives and the bin are not listed.
2. **History records the focused column's folder whenever it changes** (a post-step of `Apply`, like
   `RememberFocusedCursor`): → into a folder, ← out of one, a jump, Tab to the other pane. Moving the
   cursor within a column does not (zrr: peeked-at folders would fill it). Only real folders. Newest
   first, case-insensitive dedupe (a revisit moves to the front), cap 100, session only.
3. **Jumping builds the full chain** - drive list, `C:\`, `C:\Users`, ... target - like zrr's
   `JumpToPathAsync`, so ← walks up the real ancestry. Columns the pane already shows at the same
   position are kept (no flicker when jumping to a sibling); the rest load. The cursor in each ancestor
   lands on the next folder down through `CursorMemory`, which `DirectoryLoaded` already applies to a
   column that has no cursor yet.
4. **The Runtime resolves the path** (`ResolveJump(Pane, Path, BaseDirectory)`): quotes trimmed,
   `%VARS%` expanded, relative to the focused folder, the real letter case of every segment (Core's
   `Location` equality is ordinal, so `c:\users` must become `C:\Users` to match the listed rows). A
   file resolves to its folder with the cursor on it, so a path copied from anywhere works.
   Missing → `JumpFailed`, which is a notice and, when the path is in the history, removes it (zrr).
5. **Picker and address bar belong to the app, not the pane**, like a rename: one at a time, not while
   renaming or while a search / Leap is open. They remember the pane they act on and close if it does.
6. **Picker filtering**: AND segments over `Label + " " + Path`, migemo included; order is kept (it is
   already meaningful: section order, newest first). ↑↓ / Ctrl+P / Ctrl+N clamp at the ends, as in zrr.
7. **The destination picker leaves out the folder being copied from**: it is the newest history item
   and would always be refused. Its confirm runs the same checks as `c` / `m` between panes.
8. **Ctrl+L starts from the focused column's own folder** (Explorer), all selected, and Esc / clicking
   elsewhere cancels. It reuses the mode bar's text box.

---

# Task 7c.1 — Core

**Files:** `src/Zurari.Core/JumpLists.cs` (types), `src/Zurari.Core/Transition.Jump.cs`, `Msg.cs`,
`Effect.cs`, `AppState.cs` (fields, invariants), `Transition.cs` (dispatch, post-step),
`Transition.Split.cs` (`TransferTo` shared with the picker), `Transition.Modes.cs` (migemo into the picker);
tests `tests/Zurari.Core.Tests/JumpListTests.cs`, `TransitionProperties.cs`.

- [x] `History` recorded on focus change; cap, dedupe, newest first; invariants.
- [x] `OpenPicker(Bookmarks|History)`, `PickerTextChanged`, `PickerStep`, `PickerSelect`, `PickerConfirm`,
      `PickerCancel`; empty lists are a notice, not an empty picker.
- [x] `CopyToOtherPane` with one pane opens the destination picker; confirming copies / moves.
- [x] `BeginAddress`, `AddressTextChanged`, `EndAddress(Submit)` → `Effect.ResolveJump`.
- [x] `JumpResolved` builds the chain (kept columns, cursor memory, reveal of a file); `JumpFailed` notice
      and history removal; a jump into a closed pane is ignored.

# Task 7c.2 — Runtime

- [x] `ExecuteResolveJump`: trim quotes, expand variables, combine with the base, `GetFullPath`, real case
      per segment, drive letter upper-case; directory / file / missing. Tests with a temp tree.

# Task 7c.3 — Controls + App

- [x] `Zurari.Controls.ListPicker`: title, text box, list (label + dim path), count; reports text, keys and
      clicks; knows nothing of Core.
- [x] Overlay in `MainWindow` over the panes; `KeyMap.ResolvePickerKey`, `ResolveAddressKey`.
- [x] Keys: `b` pins, Shift+B = Ctrl+B, `h` history, Ctrl+L address bar. Status hints updated.

# Task 7c.4 — Manual verification and documents

- [x] Hands-on: `b` / `h` jump and the chain looks right (← walks up); migemo in the picker; Ctrl+L with
      a folder, a file, `%USERPROFILE%`, `~`, a bare `c:`, a relative path, a missing path (red notice line,
      gone on the next key); `c` / `m` without a split.
      Exe under test: the Debug build `src\Zurari.App\bin\Debug\net8.0-windows\Zurari.App.exe`
      (rebuilt by every `scripts/check.ps1`). Work only inside the user's prepared test folder.
- [x] Roadmap, phase-7 summary, spec updated.

---

# Records

- 2026-12-05: plan drafted; GUI mockups (picker, address bar, destination picker) shown to the user
  before implementation.
- 2026-12-05: 7c.1-7c.3 implemented. New: `JumpLists.cs`, `Transition.Jump.cs` (Core),
  `JumpResolver.cs` (Runtime), `ListPicker.cs` (Controls), `MainWindow.Picker.cs` (App). Found while
  testing: a pane opened by Ctrl+W has no drive list, so the pins are read from any pane's (decision 1).
  `c`/`m` without a split no longer says 分割していません; the old test now checks the empty-candidates
  notice. `scripts/check.ps1` green (Core 545, Runtime 218, Controls 122, App 245, Shell 57,
  Gallery 21, Arch 7).
- 2026-12-05: headless E2E through the real Runtime (`JumpE2ETests`): Ctrl+L with a file path typed in
  the wrong case lands on the file with the drive list and every ancestor above it, cursors on the way
  down; a missing history entry is a notice and leaves the history. A GUI check driven by Claude was
  abandoned (the window could not be brought to the front); the hands-on check stays with the user and
  is to be done only inside the user's prepared test folder.
- 2026-12-05: first hands-on round by the user found three things, fixed: Ctrl+L `c:` went to the
  process's current folder on C: (now a bare or drive-relative `c:` is the drive root); `~` now
  expands to %USERPROFILE%; a notice (e.g. 見つかりません) stayed after the next key and was easy to miss
  in black at the end of the status bar - now any key dismisses it (`Msg.DismissNotice`, sent by the
  window ahead of the key's own message) and it has its own red line between the path bar and the
  status bar (`9d99fd3`).
- 2026-12-05: hands-on re-check by the user: OK. 7c complete.
- Not done (deliberately): rewriting history when a folder is renamed (zrr does it); a stale entry is
  removed when picked instead.
