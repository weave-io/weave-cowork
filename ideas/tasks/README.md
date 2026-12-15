# Tasks: threads that agents take from a queue

**Status:** seed · **Contexts:** Conversation, Agents, Runners · **Updated:** 2026-12-03

**In one line:** a thread can be a task with a state CoWork keeps, so team agents take ready tasks from a project's
queue, one agent per task, and a task can wait for others to finish.

## Why

Today an agent works when someone mentions it. Work bigger than one conversation, such as "fix these twelve
vulnerable packages" or "review every pull request from this week", has no queue. Nothing says which agent holds which
piece, what is waiting for what, or that a piece held by a crashed agent should go back to the queue. Several team
agents working in one project need that.

## What it could look like

1. Alex posts two tasks in #checkout-app: "fix the rounding in partial refunds" (label `step=fix`) and "review the
   rounding fix", which needs the first. Each shows as a card with its state: ready, and waiting for the fix.
2. The project's fixer agent takes the oldest ready task labelled `step=fix`. Its card says "taken by fixer · working".
   The thread is its harness session, as any thread with an agent is.
3. The runner keeps the claim alive while the harness session runs. If the sandbox or the runner dies, the claim runs
   out and the task is ready again. If two agents try to take one task at once, one gets it.
4. The fixer needs a decision ("this changes the refund API, OK?"). The task is blocked, and the ask goes to whoever
   answers for the fixer, as asks do today.
5. The fix is done; the review task becomes ready and the reviewer agent takes it.
6. The project has a task list: ready, taken by whom, blocked on whom, waiting for what, done.

## How it fits CoWork

- **One piece of work, one harness session** stays: a task is a thread.
- **Conversation** keeps the task's text, labels and state. **Agents** decide which agent may take which tasks.
  **Runners** renew the claim while the harness session is alive, so a claim follows the session's real life rather
  than a timer the agent has to remember.
- **Who answers approves** is unchanged: a blocked task's ask goes to whoever answers for the agent.
- The state changes are events, like everything else in the thread's stream.

## New words

- **task** (proposed): a thread with a state that agents take from a queue.
- **claim** (proposed): an agent's hold on a task, which runs out unless it's renewed.
- **ready**, **waiting**, **blocked** (proposed): task states.

## Unknowns

1. **Who makes tasks?** Anyone in the project, or only leads. Recommend anyone in the project, the way anyone can
   start a thread.
2. **Which agents take tasks?** Team agents only, or personal agents too (only their owner's tasks). Recommend team
   agents first.
3. **How a claim stays alive.** The runner renews it while the harness session runs (recommended), or the agent calls
   a tool. Board leaves it to the agent and caps a lease at 5 minutes on Vercel's hosted board.
4. **A review that sends work back.** Reopen the fix, or start a new task that needs the review. Board left this open.
5. **Agent-to-agent turns.** Does a hand-off from the fixer to the reviewer count towards the limit of 3 turns without
   a person?

## Where it came from

- Vercel board's tasks: `packages/board/docs/01-board/11-tasks.md`, and its `swarm` template. See
  [sources/vercel-board.md](../sources/vercel-board.md).
- Linear's agent sessions, in the collaboration plan's "What others do" (`mockups/cowork/collab-plan.html`).

## History

- 2026-12-03 · seed · written down from the comparison with Vercel board.
- 2026-12-13 · seed · the word **task** settled (AGENTS.md): one agent's work in one thread, followed by a state machine
  in Agents. A mention is the first way a task starts (`docs/architecture/event-model/mention-becomes-a-task.html, built`). The
  queue, labels and dependencies here are still undecided.
