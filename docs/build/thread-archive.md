# Build brief: thread archive

[ideas/thread-lifecycle](../../ideas/thread-lifecycle/README.md), agreed with the user on 16 December 2026: proposal B,
"done, then archived", with every recommendation in the idea's unknowns, and the word **archived**.

- **Prototype:** [mockups/cowork/thread-lifecycle.html](../../mockups/cowork/thread-lifecycle.html). Build what it shows,
  and nothing more.
- **Planned change:** `threadArchive`, applied slice by slice; with slice 5 nothing was left, so its file went and its
  flows and its parts view (`threadArchiveParts`) are in [views.c4](../architecture/model/views.c4).
- **Event-model board:**
  [docs/architecture/event-model/thread-archive.html](../architecture/event-model/thread-archive.html).

Session a206cc7a ("Thread Lifecycles") coordinates the build and starts one Fleet session per slice. Each slice is one
pull request, with its tests, CI green and a live check with a real harness; each session updates its own row.

## Slices

| # | Slice | Demo sentence | State |
|---|-------|---------------|-------|
| 1 | Resolving frees the slot | fixer resolves Rosa's thread and its sandbox on pool-01 stops at once; the volume stays. | built (session 03e83a91): Stop a done thread's sandbox suspends it (reason done) as soon as the turn that resolved it ends, and the thread says so under its outcome |
| 2 | Reopen as an event | Sam's reply reopens fixer's done thread and the thread's stream says so. | built (session cb80a49a): Take reply and an edit an agent is told about send Reopen thread (`ThreadReopened`, caused by the reply); the projections reopen on a reply only for events stored before (`log_eras`, migration 055) |
| 3 | Archiving | Rosa archives a done thread: it moves to Archived, read only, still found in search, and its volume is deleted. | built (session main-58): Archive thread (`ThreadArchived` in thread-{root}, who and why "person"; `POST /api/threads/{id}/archive`, 403 / 409), the done banner with Archive and its dialog, the archived note and line, the list's Archived row and `?archived=true`; posts, edits and Reopen answer 409 {archived: true}; Task states end the thread's tasks (`over`); search marks it archived; Retire an archived thread's sandbox replaces the 7-day Retire (migration 057) |
| 4 | The timers | A done thread archives itself after 7 days, and one nobody resolved after 30 days without a post. | built (session main-63): the view Threads to archive (`ThreadsToArchive`, table `threads_to_archive`, migration 059, read from the log on upgrade) and the automation Archive done and quiet threads (`ArchiveTimers.Run`, every second in the sandbox reaper, at most 25 a round, oldest first) send Archive thread as CoWork, why `done` or `quiet`, with `after`; the line says which rule did it; Sandboxes' "Archive a done thread after" (stored as `sandbox_retention_seconds`); 30 days fixed (`COWORK_ARCHIVE_QUIET_SECONDS` for live checks) |
| 5 | Continue in a new thread | Sam continues an archived thread in a new one that links back. | built (session main-65): Continue in a new thread (`POST /api/threads/{id}/continue`, 404 / 409) posts through `Dispatcher.Post` and opens a thread whose `ThreadStarted` carries `continues` and the archived thread's slug (its branch; migration 065); the thread answer's `continues` (title, outcome, branch) and `continuedIn`; the first prompt's `continues-thread`; the archived note's button and dialog, the "Continues …" card; a pool or a runner starts a branch the repository already has from it; a pool starts it from the archived thread's kept volume when it has one (`SandboxWorkspace.ContinuesFrom`, pool protocol version 2, so commits never pushed come too; the new sandbox waits for that pool, and the kept volume goes once it has started). Live checks: `tests/live/thread-continue.mjs` (a team agent), `tests/live/thread-continue-kept-work.mjs` (its commits never pushed) and `tests/live/thread-continue-offline-runner.mjs` (a personal agent's thread archived while its runner was away, then continued: the worktree stays for the continuing thread) |
| 6 | A personal agent's harness session and worktree | Archiving Sam's thread ends researcher's harness session and removes its worktree on Sam's machine. | built (session main-66): End harness sessions (`EndHarnessSessions`) sends a personal agent's runner EndThread for any ThreadArchived, now or when it next connects, once per connection; the runner (`AcpAdapter.EndThread`, `Workspaces.End`) cancels a running turn, closes the harness session (ACP `session/close`), forgets it, stops the harness if no other thread uses it, and removes the worktree, keeping the branch if it has commits and the whole worktree if it has changes not committed; its answer is recorded as `HarnessSessionEnded`. The runner link's version 4 |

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

## 4 · The timers

**Threads to archive** (Conversation, `ThreadsToArchive` in `ArchiveTimers.cs`) is a view of when each thread was done
(`ThreadResolved`; `ThreadReopened` clears it) and when it last had a post (`ThreadStarted`, `MessagePosted`, an agent's `AgentReplied`); archiving
takes it out. **Archive done and quiet threads** (`ArchiveTimers.Run`) works through it every second from the sandbox
reaper, with the time passed in: a done thread the setting's time after it was resolved, a thread nobody resolved after 30
days without a post, neither while a turn runs or an ask waits. It sends slice 3's Archive thread as CoWork (by nobody),
why `done` or `quiet`, with `after` (the rule's time in seconds), so the thread's line says "Archived 7 days after it was
done." or "Archived after 30 days without a post." Retire an archived thread's sandbox then deletes the volume as for a
person's archive.

The setting is Sandboxes' **Archive a done thread after** (API `archiveDoneSeconds`; `retentionSeconds` still taken),
stored as before: `sandbox_retention_seconds`, `SandboxRetentionSet`. The 30 days are fixed, as agreed;
`COWORK_ARCHIVE_QUIET_SECONDS` shortens them for live checks. A server from before reads the view from the log once
(migration 059); the timers then archive its old done and quiet threads at most 25 a round, oldest first, one write
each. Model: `toArchive` and `archiveTimers` in `contexts/conversation.c4`, the flow `timerArchives` in `views.c4`.
Live check: `tests/live/archive-timers.mjs`.

## 5 · Continue in a new thread: work that was never pushed

A thread that continues an archived one works on its branch in a new sandbox. When the archived thread's volume was kept for its changes
(`SandboxKept`), its branch may exist only there, so the scheduler (`Sandboxes.KeptFor`) sends the new sandbox's spec the kept sandbox in
`SandboxWorkspace.ContinuesFrom`, and places the sandbox on the pool that has the volume, online or not, as a resume waits for its own: the
starting card says "Waiting for pool-01 to come back online: it has the archived thread's workspace". The field is the pool protocol's version 2
(`PoolProtocol`): a pool says the version it speaks in its hello, and the server sends the field only to a pool that speaks it; a pool from before
(online, saying no version) gets none and the sandbox may go anywhere, its branch starting as before. The pool mounts the kept volume read only in
the container that prepares the new one, under the kept sandbox's lock (so a delete of it waits), and starts the branch from the kept volume's,
unless the repository's branch already has all of it (`PoolLink.PrepareRepository`).

**Free a continued thread's kept volume** (`Sandboxes.FreeContinued`, every second in the sandbox reaper) then deletes the kept volume, once the new
sandbox has started from it (`SandboxStarted` with `continuesFrom`): `SandboxDeleteRequested` because `continued`, and the pool's Delete with
`CommitsCopied`, so commits (now in the continuing thread's volume) don't keep it, but changes not committed still do, as the agreed rule says. The
archived thread's outcome then says its branch went on "in the thread that continues it". The continuing thread's own volume follows the same rule
when it's archived. Nothing is pushed: CoWork never writes to the repository on an agent's behalf without a task's access. Live check:
`tests/live/thread-continue-kept-work.mjs`.

**When the kept volume's pool was removed**, the archived thread's work went with it: its sandbox is lost, and `KeptFor` finds nothing, so the new
sandbox starts on any pool from the branch as the repository has it. Its starting card says so ("pool-01 was removed with the archived thread's
workspace, so anything it never pushed went with it. fixer starts on another pool, from the branch as the repository has it"), while it waits and
once it runs: `SandboxRequested` carries `keptLost` (the removed pool's name) when the thread is continued after the removal, and a continuation
already waiting for that pool gets `KeptVolumeLost` when it's removed (`Sandboxes.OnPoolRemoved`), which stops it waiting for the pool and places
it elsewhere. A volume deleted with no changes says nothing: nothing went with the pool. Live check: `tests/live/thread-continue-pool-removed.mjs`.

## 6 · A personal agent's harness session and worktree

**End harness sessions** (Runners, `Runners/EndHarnessSessions.cs`) is an automation over archived threads with a personal
agent in them and no `HarnessSessionEnded` from that agent yet, a query on the log. It wakes on any `ThreadArchived` (a
person's or a timer's) and when a runner connects, and every 5 seconds besides, and sends the agent's runner **EndThread**
(`CoWork.Contracts`, the runner link's version 4) with where the thread worked, as a delivery says it, so a restarted
runner finds the worktree again. It's sent once per runner connection: a runner from before has no handler and ignores
it, and gets it again each time it connects. A team agent's thread is never in it: its sandbox's volume is deleted
instead.

The runner (`AcpAdapter.EndThread`) stops a turn that somehow runs (ACP `session/cancel`), closes the harness session when
the harness says it can (`sessionCapabilities.close`, as OpenCode 2.4.1 does: ACP `session/close`), forgets it in the
session store so it's never loaded again, revokes its tools credential, and stops the harness process when no other
thread uses it (by its process group, never by name). Then `Workspaces.End` removes the thread's own place, as a
sandbox's volume is handled: a worktree with changes to tracked files not committed is kept whole; otherwise it's
removed, and its branch is deleted when it has no commits that aren't on its base (`origin/<branch>` for a repository,
the branch it started from for a git folder) and kept when it has. Only a `cowork/…` branch is ever deleted. A thread's
own empty folder (no workspace) is removed; a plain folder and the agent folder stay.

A thread that continues an archived one (slice 5) takes its slug, so it works on the same branch, in the same worktree.
An EndThread that reaches a runner late (it was away when the thread was archived, and someone continued the thread
meanwhile) must not take that worktree away, so there are two guards. The server sends `KeepWorkspace` when a thread
that isn't archived has the archived thread's slug, and then no `ThreadWorkspace`: a runner built between EndThread and
`KeepWorkspace` (16 December 2026, a couple of hours) ignores the flag and would remove the workspace it's given, so it's
given none and removes nothing. The runner never removes a worktree, or deletes its branch, while
another of its live harness sessions works there. In both cases the archived thread's own harness session still ends
and is forgotten. The runner answers with
**HarnessSessionEnded** (removed, kept or none; the branch and whether it stays; why), which **Record harness session
ended** stores as `HarnessSessionEnded` in the thread's stream, by the agent, once; it's refused for a thread that isn't
archived or an agent that isn't in it. Nothing shows on screen.

Where agents run says "Removing archived threads' worktrees needs a newer runner." for a personal agent's runner that
answers version 3; a sandbox's runner at version 3 is not flagged, since it is never sent EndThread.

The architecture model has `endSessions` and `adapter.endThread` in `contexts/runners.c4` and the flow
`archiveEndsTheHarnessSession` in `views.c4`. Live checks: `tests/live/thread-archive-end-thread.mjs`;
`tests/live/thread-continue-offline-runner.mjs` and, for a runner from before `KeepWorkspace`,
`tests/live/thread-continue-offline-older-runner.mjs` (a late EndThread after someone continued the thread).
