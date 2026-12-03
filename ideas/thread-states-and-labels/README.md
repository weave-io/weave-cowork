# Thread states and labels you can wait on

**Status:** seed · **Contexts:** Conversation · **Updated:** 2026-12-03

**In one line:** every thread shows one clear state, and carries labels (`key=value`) that people filter by and agents
wait on.

## Why

In a busy channel you can't tell which threads need you, which are working and which have gone quiet. And an agent
that's waiting for something (a review, a deploy, a person) has no way to say "wake me when this changes" except
polling.

## What it could look like

- Each thread has one state, from what CoWork already knows: **starting**, **working**, **waiting for Rosa**,
  **not responding** (working, but nothing from the harness for a while), **failed**, **done**.
- The thread list filters by state: "waiting for me" is one click.
- Labels on a thread: `area=refunds`, `pr=open`, `review=approved`. Anyone who can post may set them. States are
  labels CoWork keeps itself (under a reserved prefix), so they filter and wait the same way.
- An agent calls `cowork_wait` for `review=approved` on its thread and its harness session ends its turn; CoWork sends
  it a message when the label changes.

## How it fits CoWork

- **Conversation** owns labels. States come from the **Runners** context's harness-session events and from asks, and
  are translated at the boundary.
- Waiting on a label replaces polling for the [sync](../sync-with-other-tools/README.md) and
  [tasks](../tasks/README.md) ideas, so this one is likely to come first if either is agreed.

## New words

- **label** (proposed): a `key=value` on a thread.
- **thread state** (proposed), and the state names above.

## Unknowns

1. **The state names.** The list above, or Linear's (pending, active, awaiting input, error, complete, stale).
2. **"Not responding" after how long?** Linear says 10 seconds without activity. Recommend 60 seconds for a harness,
   since a model can think that long.
3. **Who may set labels.** Anyone who can post (recommended), or leads only.

## Where it came from

- Linear's agent session states, in the collaboration plan's "What others do" (`mockups/cowork/collab-plan.html`).
- Vercel board's labels and `vb wait --label`; see [sources/vercel-board.md](../sources/vercel-board.md).

## History

- 2026-12-03 · seed · written down from the collaboration plan and the comparison with Vercel board.
