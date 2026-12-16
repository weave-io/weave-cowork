# Build brief: thread archive

[ideas/thread-lifecycle](../../ideas/thread-lifecycle/README.md), agreed with the user on 16 December 2026: proposal B,
"done, then archived", with every recommendation in the idea's unknowns, and the word **archived**.

- **Prototype:** [mockups/cowork/thread-lifecycle.html](../../mockups/cowork/thread-lifecycle.html). Build what it shows,
  and nothing more.
- **Planned change:** `threadArchive` in
  [docs/architecture/model/proposals/thread-archive.c4](../architecture/model/proposals/thread-archive.c4). Each slice
  applies its part.
- **Event-model board:**
  [docs/architecture/event-model/thread-archive.html](../architecture/event-model/thread-archive.html).

Session a206cc7a ("Thread Lifecycles") coordinates the build and starts one Fleet session per slice. Each slice is one
pull request, with its tests, CI green and a live check with a real harness; each session updates its own row.

## Slices

| # | Slice | Demo sentence | State |
|---|-------|---------------|-------|
| 1 | Resolving frees the slot | fixer resolves Rosa's thread and its sandbox on pool-01 stops at once; the volume stays. | building (session 03e83a91) |
| 2 | Reopen as an event | Sam's reply reopens fixer's done thread and the thread's stream says so. | built (session cb80a49a): Take reply and an edit an agent is told about send Reopen thread (`ThreadReopened`, caused by the reply); the projections reopen on a reply only for events stored before (`log_eras`, migration 055) |
| 3 | Archiving | Rosa archives a done thread: it moves to Archived, read only, still found in search, and its volume is deleted. | not started |
| 4 | The timers | A done thread archives itself after 7 days, and one nobody resolved after 30 days without a post. | not started |
| 5 | Continue in a new thread | Sam continues an archived thread in a new one that links back. | not started |
| 6 | A personal agent's harness session and worktree | Archiving Sam's thread ends researcher's harness session and removes its worktree on Sam's machine. | not started |
