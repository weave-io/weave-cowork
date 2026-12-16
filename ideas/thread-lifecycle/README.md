# A thread's life cycle: when a thread ends, and what it frees

**Status:** prototype · **Contexts:** Conversation, Agents, Sandboxing, Runners · **Updated:** 2026-12-16

**In one line:** a thread gets an end. Resolving it frees its sandbox's slot at once, and closing it (or a timer) ends
its agents' harness sessions and frees the sandbox's volume and the owner's worktree.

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
- **B · Done, then closed** (recommended). Done can reopen; **closed** is final: agents leave, harness sessions end,
  the volume goes (the branch stays if it has changes), the thread is read only and moves to Closed. People close it
  (whoever started it, whoever answers for its agents, a lead), or a timer does: 7 days after done, 30 days quiet if
  never done. A later question becomes a new thread that links back.
- **C · Quiet threads archive themselves.** Like Discord: after a quiet time set per channel, any thread archives,
  done or not; a reply brings it back with a fresh sandbox.

## How it fits CoWork

- **Conversation** owns the thread's end (`ThreadClosed` or `ThreadArchived`); the thread list and the composer read it.
- **Agents:** tasks end for good on close; agents may resolve but never close.
- **Sandboxing:** two automations, both with commands that exist: suspend a done thread's sandbox, and delete a closed
  thread's volume (replacing today's 7-day retention, which only covers done threads).
- **Runners:** a new message to a personal agent's runner, to end the thread's harness session and remove its
  worktree. A contract change in `CoWork.Contracts`.
- **A tension found:** reopening a done thread happens in a projection (`Sandboxes.cs`, on `MessageDelivered` and
  `TaskTookReply`) with no `ThreadReopened` event. It should move into the decision that takes the reply.

## New words

- **closed** (proposed, Conversation): a thread nobody can post in and no agent can act in. Or **archived**, for C.

## Unknowns

Written up with options, costs and a recommendation in the prototype's "Decisions for you":

1. Which shape: A, B or C. Recommend B.
2. Should resolving stop the sandbox at once? Recommend yes.
3. Who may close a thread. Recommend whoever started it, whoever answers for its agents, and leads.
4. When a done thread closes by itself. Recommend 7 days, the setting that keeps a done thread's volume today.
5. Threads nobody resolves. Recommend closing after 30 days without a post.
6. A message to a closed thread. Recommend "Continue in a new thread".
7. The word: closed or archived. Recommend closed for B.
8. A personal agent's worktree on close. Recommend removed, the branch kept.

## Where it came from

- The user, 16 Dec 2026: who decides when a thread is done, and releasing its sandbox when it's closed.
- Related: [thread states and labels](../thread-states-and-labels/README.md), [thousands of threads](../thousands-of-threads/README.md).

## History

- 2026-12-16 · prototype · three proposals and their decisions in `mockups/cowork/thread-lifecycle.html`.
