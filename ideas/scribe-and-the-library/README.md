# scribe and the library

**Status:** prototype · **Contexts:** Agents, Artifacts · **Updated:** 2026-12-03

**In one line:** a team agent called scribe reads finished threads, notes and quotes across the projects it's added
to, and keeps a library of topics, decisions and digests, so the next person finds the decision instead of the
argument about it.

## Why

Projects keep threads small and separate, which is right for the work. The cost is that what's learnt is spread over
hundreds of threads in several projects.

## What it could look like

- A thread is resolved. scribe files it under a topic that can cross projects ("Refunds and rounding: 3 projects, 14
  threads") and records the decision.
- Anyone can press "Record as decision" on a post; the thread's people can edit or remove what scribe wrote.
- scribe spots the same problem in two projects and tells both leads, who decide whether to link the threads.
- Digests per project on Fridays, and "quoted most", which finds the useful parts of long documents.
- "@scribe what did we decide about refunds?" answers with links.
- You see a library entry only if you can see every thread it came from, so Rosa and a guest see different
  libraries.

## How it fits CoWork

- scribe is an ordinary **team agent** with tools that read outcomes, notes, quotes and library documents in the
  projects an admin adds it to, and write only to the library. No DMs, no excluded channels, and no full transcripts
  unless it opens a thread to check one.
- The library is an **Artifacts** concern: entries are versioned like pages.
- Its digests need [agents that start themselves](../agents-that-start-themselves/README.md).

## New words

- **library** (proposed): what outlives a thread, kept by scribe.
- **topic**, **decision**, **digest** (proposed): kinds of library entry.

## Unknowns

Decision 5 of the collaboration plan:

1. **The librarian.** A team agent writing to a server-wide library, with each entry visible only to people who can
   see all its sources (recommended); a library per project with no cross-project view; or summaries the server
   makes without an agent.

## Where it came from

- The collaboration plan, "Librarian" and decision 5 (`mockups/cowork/collab-plan.html`), and its prototype screen
  "Library" (`mockups/cowork/collab.html`). Planned there as slice 5. The plan says "agent template"; the settled word
  is team agent.

## History

- 2026-11-29 · prototype · in the collaboration plan and prototype.
- 2026-12-03 · moved here.
