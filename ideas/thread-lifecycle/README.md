# A thread's life cycle: when a thread ends, and what it frees

**Status:** built (proposal B, every recommendation) · **Contexts:** Conversation, Agents, Sandboxing, Runners · **Updated:** 2026-12-16

**In one line:** a thread gets an end, **archived**. Resolving it frees its sandbox's slot at once; archiving it (a
person or a timer) takes it out of the list, ends its agents' harness sessions and frees the sandbox's volume and the
owner's worktree, while its whole history stays for search, people and the librarian.

## Why

Today a thread is **done** when an agent resolves it (`cowork_resolve_thread`) or whoever answers for the agent, or
whoever started the thread, gives the agent's post a ✅. Nothing ever **ends** a thread:

- any new message opens a done thread again, so an agent can always react;
- a done thread's sandbox keeps its slot until it has been idle for 15 minutes;
- a done thread's volume goes after 7 days, but a thread nobody resolves keeps its volume forever;
- a personal agent's harness session and worktree stay on the owner's machine forever;
- no thread ever leaves the list.

## What it could look like

The prototype (`mockups/cowork/thread-lifecycle.html`) walks one thread through three proposals:

- **A · Done frees the slot.** Resolving stops the sandbox at once. Nothing else changes.
- **B · Done, then archived** (recommended). Done can reopen; **archived** is final: agents leave, harness sessions
  end, the volume goes (the branch stays if it has changes), and the thread moves to Archived, read only. People
  archive it (whoever started it, whoever answers for its agents, a lead), or a timer does: 7 days after done, 30 days
  quiet if never done. A later question becomes a new thread that links back.
- **C · Quiet threads archive themselves.** Like Discord: after a quiet time set per channel, any thread archives,
  done or not; a reply brings it back with a fresh sandbox.

## What archiving keeps (settled with the user, 16 Dec 2026)

Archiving hides a thread; it never deletes what was said. Its events stay as they are; it stays in search (marked
archived) and opens read only from the channel's Archived list; agents still read it (`cowork_search`,
`cowork_read_channel`), and the librarian ([library catalogue](../library-catalogue/README.md), PR #225) files it: on
resolve as planned there, or on archive for a thread nobody resolved. Because an archived thread never changes again
(in B), it can later move to **cold storage**: its view rows dropped and rebuilt from events on demand, its events in a
cheaper store. Not in the first version.

## How it fits CoWork

- **Conversation** owns the thread's end (`ThreadArchived`); the thread list, the composer and search read it.
- **Agents:** tasks end for good on archive; agents may resolve but never archive.
- **Sandboxing:** two automations, both with commands that exist: suspend a done thread's sandbox, and delete an archived
  thread's volume (replacing today's 7-day retention, which only covers done threads).
- **Runners:** a new message to a personal agent's runner, to end the thread's harness session and remove its
  worktree. A contract change in `CoWork.Contracts`.
- **A tension found:** reopening a done thread happens in a projection (`Sandboxes.cs`, on `MessageDelivered` and
  `TaskTookReply`) with no `ThreadReopened` event. It should move into the decision that takes the reply.

## New words

- **archived** (Conversation, settled with the user 16 Dec 2026): a thread taken out of the list, whose agents have left
  and whose sandbox is freed, with its whole history kept for search, people and agents. Never "closed" or "deleted".

## Unknowns

Decided on 16 December 2026: **proposal B, with every recommendation below**, and the word **archived**. The planned
change was `threadArchive` (applied slice by slice, its file removed once built), its board
`docs/architecture/event-model/thread-archive.html`.

1. Which shape: A, B or C. Recommend B.
2. Should resolving stop the sandbox at once? Recommend yes.
3. Who may archive a thread. Recommend whoever started it, whoever answers for its agents, and leads.
4. When a done thread archives by itself. Recommend 7 days, the setting that keeps a done thread's volume today.
5. Threads nobody resolves. Recommend archiving after 30 days without a post.
6. A message to an archived thread. Recommend "Continue in a new thread" (it keeps archived threads unchanging, for
   cold storage).
7. A personal agent's worktree on archive. Recommend removed, the branch kept.

## Where it came from

- The user, 16 Dec 2026: who decides when a thread is done, and releasing its sandbox when it's closed.
- Related: [thread states and labels](../thread-states-and-labels/README.md), [thousands of threads](../thousands-of-threads/README.md).

## History

- 2026-12-16 · prototype · three proposals and their decisions in `mockups/cowork/thread-lifecycle.html`.
- 2026-12-16 · the user settled the word **archived**, and that an archived thread keeps its history for search and
  the librarian, with cold storage possible later.
- 2026-12-16 · agreed · proposal B with all seven recommendations; planned change and board drawn. Built in a session of
  its own.
- 2026-12-16 · building · slices in `docs/build/thread-archive.md`. Slice 1 built: resolving stops the thread's sandbox at
  once (Stop a done thread's sandbox), the volume kept.
- 2026-12-16 · building · slice 4 built: the timers. CoWork archives a done thread "Archive a done thread after" (7 days)
  after it was resolved, and a thread nobody resolved after 30 days without a post; the line says which rule did it.
- 2026-12-16 · building · slice 5 built: Continue in a new thread opens a thread in the same channel that continues the archived one (on its
  branch, quoting its outcome); the archived thread says where it was continued.
- 2026-12-16 · building · a continued thread starts its branch from the archived thread's kept volume, so commits never pushed come too.
- 2026-12-16 · building · slice 6 built: archiving ends a personal agent's harness session on its runner and removes the
  thread's worktree, the branch kept when it has commits (End harness sessions, EndThread).
