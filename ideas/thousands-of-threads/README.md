# Thousands of threads

**Status:** prototype · **Contexts:** Sandboxing, Runners · **Updated:** 2026-12-03

**In one line:** CoWork keeps working at 2,000 threads a day: a person waiting is served first, untrusted code runs in
a stronger sandbox, and a cloud pool takes the overflow.

## Why

Threads are cheap (rows and events). Sandboxes are the cost, and a sandbox runs only while there's work. The
collaboration plan's model: at 2,000 threads a day, about 110 sandboxes at the busiest hour and around 280 GB of
memory, which is three 128 GB machines or a cloud pool.

## What it could look like

A test with 500 made-up threads on two pools: the queue serves people before triggered work, caps per project hold,
overflow starts on a cloud pool up to a daily amount, and a gVisor pool runs guests' threads. Measured, with the
numbers in the build log.

## How it fits CoWork

- **The pool protocol stays as it is.** What's added: a runtime per pool (gVisor or microVMs where code isn't
  trusted), a cloud pool for overflow, a queue that serves a waiting person first with caps per project, and a
  5-minute idle time instead of 15.
- **Disk:** a thread's copy of a repository made with reflinks costs only what it changes.
- **The server:** one node goes a long way. Postgres for events, a SignalR backplane and a separate gateway only
  when a team needs them.
- **What breaks first:** rate limits at the model provider, well before the machines; and harnesses whose resume
  (`session/load`) doesn't work.
- Stage 1 of the sandbox plan (`mockups/cowork/foundations-roadmap.html`) builds much of the ground for this: brief
  1.7, the rules for where a thread runs, is the first step.

## Unknowns

Decision 7 of the collaboration plan:

1. **Scale.** Keep the pool contract and add the above, with the server on one node (recommended), or move to
   Kubernetes agent-sandbox now: the best density, but a cluster becomes a requirement for a self-hosted tool.

## Where it came from

- The collaboration plan, "Scale and sandboxes" with its capacity model, and decision 7
  (`mockups/cowork/collab-plan.html`); its prototype screen "Thousands of threads" (`mockups/cowork/collab.html`).
  Planned there as slice 6.

## History

- 2026-11-29 · prototype · in the collaboration plan and prototype.
- 2026-12-03 · moved here.
