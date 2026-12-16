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
| 1 | Resolving frees the slot | fixer resolves Rosa's thread and its sandbox on pool-01 stops at once; the volume stays. | built (session 03e83a91): Stop a done thread's sandbox suspends it (reason done) as soon as the turn that resolved it ends, and the thread says so under its outcome |
| 2 | Reopen as an event | Sam's reply reopens fixer's done thread and the thread's stream says so. | built (session cb80a49a): Take reply and an edit an agent is told about send Reopen thread (`ThreadReopened`, caused by the reply); the projections reopen on a reply only for events stored before (`log_eras`, migration 055) |
| 3 | Archiving | Rosa archives a done thread: it moves to Archived, read only, still found in search, and its volume is deleted. | built (session main-58): Archive thread (`ThreadArchived` in thread-{root}, who and why "person"; `POST /api/threads/{id}/archive`, 403 / 409), the done banner with Archive and its dialog, the archived note and line, the list's Archived row and `?archived=true`; posts, edits and Reopen answer 409 {archived: true}; Task states end the thread's tasks (`over`); search marks it archived; Retire an archived thread's sandbox replaces the 7-day Retire (migration 056) |
| 4 | The timers | A done thread archives itself after 7 days, and one nobody resolved after 30 days without a post. | not started |
| 5 | Continue in a new thread | Sam continues an archived thread in a new one that links back. | not started |
| 6 | A personal agent's harness session and worktree | Archiving Sam's thread ends researcher's harness session and removes its worktree on Sam's machine. | not started |

## 1 · Resolving frees the slot

**Stop a done thread's sandbox** (Sandboxing, `Sandboxes.StopDone`) is an automation over done threads whose team agent's
sandbox is running, with no turn open and nothing queued for it, so the turn that resolved the thread finishes first. It
sends the existing Suspend with the reason `done` (`SandboxSuspending`, then `SandboxSuspended` when the pool has
stopped the container), the same command the idle clock sends. The sandbox reaper runs it every second, before the idle
clock, so pool-01 has the slot back within a second of the turn ending instead of after the 15 idle minutes. The volume
stays, so a follow-up resumes the same workspace and harness session as before.

`SandboxSuspending` with the reason `done` also carries `linePostId` and `channelId`: the line in the thread, under the
outcome, "fixer's sandbox stopped: the thread is done. Its slot on pool-01 is free; its workspace stays, so a follow-up
picks up where it left off." The sandbox's card says "Stopped: the thread is done." Both new fields are optional: other
reasons leave them out, and nothing older is rewritten.

The architecture model has `stopOnDone` in `contexts/sandboxing.c4` and the flow `resolveFreesTheSlot` in `views.c4`.
Live check: `tests/live/resolve-frees-the-slot.mjs`.
