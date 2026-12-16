# Memory: what agents carry from one thread to the next

**Status:** prototype · **Contexts:** Agents, Runners, Projects, Conversation · **Updated:** 2026-12-16

**In one line:** agents remember short lessons and people's preferences as they work, in layers (yours, the agent's,
the project's, a private channel's, the company's), and every harness session starts with the layers that apply to it.

Prototype and proposals: [`mockups/cowork/memory.html`](../../mockups/cowork/memory.html) (three proposals, then
proposal B clicked through in 12 steps with Play; switch between Alex, Rosa and Sam; the knobs; the decisions).

## Why

Every thread is a fresh harness session (rule 2), so what an agent learns in one thread is gone in the next: fixer falls
into the same migration-number trap twice, and Rosa says "three findings at most" to reviewer in every review. Weave
Fleet solved this for one person with its memory; CoWork has many people, so the question is whose memory it is.

What's there today, from the code:

- An agent has **instructions** (`Models.cs`), which the runner puts in the first prompt of each harness session
  (`src/CoWork.Runner/Acp/AcpAdapter.cs`, `Deliver`). Nothing else carries over.
- A harness's own data is kept per agent and project (`src/CoWork.Runner/Acp/HarnessHome.cs`: `XDG_DATA_HOME` and
  `XDG_STATE_HOME` under the agent folder's `projects/<id>/harness`), so a harness's own memory, if it has one, already
  stays in its project, invisible to people.
- Skills reach sandboxes as files (`HarnessSkills.Install`) and through CoWork's MCP server (`cowork_design_guide`).

## What Fleet does (from its code, 16 Dec 2026)

- One Markdown file per memory, per person, in two lists: a repository (its main checkout's path) and the machine. No
  team or shared memory, nothing shared between machines.
- Kinds: learned, from you, added in Settings. 400 characters each; 40 per repository, 15 per machine; a save into a
  full list is refused until one is forgotten or merged with `replaces`.
- Learned memories last 7 days of use (a day with a prompt there), doubling each time the lesson is learned again
  (word-overlap match), up to 56. Told ones never expire. Expired ones are hidden, then pruned.
- All of them go into the prompt at the start of a session, frozen for the prompt cache. One switch in Settings, off
  by default; every save shows a notice with Undo.

## What it could look like (proposal B)

1. fixer hits the migration-number trap in Sam's thread and remembers it for Checkout app; the save shows in the
   thread, with how fixer knows it, Undo, Edit and Move.
2. Rosa tells reviewer "from now on: three findings at most". It goes to Rosa's own memory, shown only to her, with a
   choice to move it to the project or (with an admin) to Lumen Labs.
3. Next morning Sam gives fixer new work. It starts with 10 memories (Lumen Labs, Checkout app, its own, Sam's); anyone
   in the thread can open "What fixer started with". Rosa's aren't used: Sam gave the work.
4. When Rosa gives reviewer work, her memories come along, and only she sees them in that list.
5. In the private #payments-incident, what fixer learns is kept for that channel only.
6. "Remember we chose Tallyrate" is a decision: fixer offers Record as decision (the library) and remembers only a
   pointer to it.
7. A thread off the record saves nothing new.
8. Checkout app's memory page: told and learned, days of use left, learned again and kept longer, a pointer into the
   library.
9. Payments API asks for a lead's OK; researcher's memory waits for Rosa.
10. Sam's own memory and switches.
11. A lesson learned in two projects; Alex makes it Lumen Labs'.
12. The knobs, where each lives.

## The proposals

- **A · each agent remembers for itself:** Fleet as it is, with "repository" read as the project. About one slice. Every
  agent learns the same thing separately; a person's preferences live in one agent; a lesson from a private channel is
  used in every thread of that agent and project.
- **B · layered (recommended):** a memory belongs to a person, an agent, a project, a private channel or Lumen Labs. About
  four slices. One rule everywhere: a memory is used only where its source could be seen (the library's rule).
- **C · part of the library:** one knowledge store; lessons are library entries the librarian keeps. Waits for the
  library, every lesson goes through the librarian, entries don't expire, and personal preferences don't fit.

## Memory and the library

The library ([knowledge and answers](../knowledge-and-answers/README.md), [scribe and the
library](../scribe-and-the-library/README.md), and the Library Agents session of 16 Dec 2026) and memory both keep what
outlives a thread. **Memory is how to work**: small, pushed at the start, written by any agent as it works, learned
memories expire unless used. **The library is what we know and decided**: large, pulled when someone asks, kept and
versioned, with sources. They meet in three places: "remember that we decided…" becomes a decision in the library; a
memory can point into the library instead of copying it; a lesson learned again and again can be offered to the
librarian as a library page.

## How it fits CoWork

As an event model:

| Piece | Command | Events | Views | Automation |
|---|---|---|---|---|
| Remember | `Remember` (an agent through `cowork_remember`; a person from a post or the memory page) | `MemorySaved`, `MemoryReplaced`, `MemorySuggested` in the layer's stream (`memory-project-3`, `memory-person-7`) | the layer's memory page; the card in the thread | none |
| Keep, edit, forget, undo, move | `KeepMemory`, `EditMemory`, `ForgetMemory`, `UndoMemory`, `MoveMemory` | `MemoryKept`, `MemoryEdited`, `MemoryForgotten`, `MemoryRestored`, `MemoryMoved` | as above | none |
| Start with | none | none | **what a harness session starts with**, per agent, project, channel and who gave the work, from the events above and channel access; **days of use**, from tasks started (expiry is computed, no event) | none |
| Promote | `SuggestServerMemory` | `MemorySuggested` in `memory-server` | Lumen Labs' memory page | "whenever the same lesson is saved in two projects, suggest it to the admins" |

- **Agents** owns memory. Projects and Conversation provide who may see what, through their contracts.
- **Runners:** `DeliverMessage` gets a `Memory` field next to `Instructions`; the adapter puts it in the first prompt (or
  the harness's system prompt where it can). No harness name in the server.
- **Tension:** rule 3, "agents pull context; we don't inject it". Memory is pushed. Memories are learned instructions,
  which are pushed already; the library stays pulled. Unknown 2.
- **Architecture:** a memory part in Agents, the `Memory` field on the runner contract, and two MCP tools. The planned
  change in `docs/architecture/model/proposals/` comes once the user picks a proposal.
- **What changes for existing data:** nothing. Memory starts empty; instructions stay as they are.

## Toggles and knobs

| Knob | Who | Choices (default first) |
|---|---|---|
| Memory | admin | on · paused (kept, not used or saved) · off and forget |
| Layers in use | admin | Lumen Labs, projects, private channels, agents, people: all on |
| Budget per harness session | admin | 2,000 tokens · 1,000 · 4,000 |
| How long a learned memory lasts | admin | 7 days of use, doubling when learned again, up to 56 · 28 days · until forgotten |
| Agents' memories | lead | straight away with Undo · as suggestions a lead keeps · not saved |
| Who may edit or forget | lead | anyone in the project, leads see every change · leads only |
| Starts with | admin (team agent) or owner (personal agent) | each layer on or off: all on |
| May save | admin or owner | yes · only its own · no |
| What agents learn about me | the person | ask me first · keep with Undo · never |
| My memory is used | the person | when I gave the work · in any thread I'm in |
| Off the record | whoever started the thread, or a lead | off · on |

Always true, not knobs: a memory is used only where its source could be seen; every save shows where it happened with
Undo; anyone in a thread can see what each agent started with; your own memory is yours (admins can't read it) and is
deleted when you leave; saves that look like secrets are refused; 400 characters each, capped per layer.

## New words

None of these is settled until the user agrees.

- **memory** (proposed): a layer's list ("Checkout app's memory") and one item in it ("fixer remembered…", "3
  memories"). Not "note": [quotes and notes](../quotes-and-notes/README.md) already uses it for the canvas.
- **told** and **learned** (proposed): how a memory came, from a person or found by an agent.
- **off the record** (proposed): a thread that saves no memories.

## Unknowns

1. **Which proposal.** A (about one slice); **B (recommended, about four slices)**; C (waits for the library).
2. **Pushed or pulled.** **Loaded at the start within a budget, like instructions (recommended)**; only through a tool
   (`cowork_recall`; keeps rule 3, but agents forget to look); titles loaded, text through a tool.
3. **Where an agent's lesson goes by default.** **The project's memory (recommended)**; the agent's own; the agent picks
   each time (Fleet's way).
4. **Personal memory in shared threads.** **Used when that person gave the work (recommended)**; for everyone in the
   thread; only in direct messages.
5. **Lessons from private channels and direct messages.** **Kept for that channel only (recommended)**; not saved; saved
   to the project with a person's OK.
6. **Save straight away or suggest.** **Straight away with Undo, with a project knob for suggestions (recommended)**;
   always suggestions (Devin's way); always straight away (Fleet's way).
7. **How long a learned memory lasts.** **Fleet's: 7 days of use, doubling, up to 56 (recommended)**; Copilot's 28 days;
   until forgotten.
8. **The harnesses' own memory** (Claude Code's auto memory, files an agent writes in its agent folder). **Turn it off in
   sandboxes and tell personal agents' owners (recommended)**; leave it (a second, invisible memory per agent and
   project); read it in once, then turn it off.
9. **Words.** **"memory", told and learned, off the record (recommended)**; "note" as in Fleet (and rename the canvas's
   notes); "lesson" and "preference".

## What it would take (B)

1. **Project and agent memory** (Agents, Runners): told and learned, loaded at the start, saved with Undo, the memory
   page. *"fixer learns the migration trap in one thread and walks around it in the next."*
2. **Your own memory** (Agents, Identity): "from now on" saved to you, used when you give the work, ask-me-first.
   *"reviewer keeps Rosa's three-findings rule; Sam's reviews are unchanged."*
3. **Private channels and off the record** (Agents, Conversation). *"What fixer learns in #payments-incident never
   reaches #checkout-app."*
4. **Lumen Labs memory and the knobs**, with promotion from two projects. *"Alex makes a lesson from two projects
   everyone's."*

## Where it came from

- The user, 16 Dec 2026: "a memory system very similar to what we have in Weave Fleet", personal or shared across the
  organisation, and how it relates to the library agent.
- Weave Fleet's memory, read from its source (`src/WeaveFleet.Application/Memory/`) on 16 Dec 2026.
- Research (as of 16 Dec 2026):
  - GitHub Copilot Memory: per repository, shared by everyone with access, each memory cites code and is checked
    against the branch before use, expires after 28 days unless used again.
    <https://github.blog/changelog/2026-01-15-agentic-memory-for-github-copilot-is-in-public-preview/>,
    <https://github.blog/changelog/2026-03-04-copilot-memory-now-on-by-default-for-pro-and-pro-users-in-public-preview/>
  - Claude memory for teams: per project and per person; an owner turns it on and members opt in; incognito chats save
    nothing; owners can't see members' memories. <https://claude.com/blog/memory>
  - Devin Knowledge: organisation, enterprise and repo-pinned levels, each item with a trigger; Devin suggests items
    from feedback and a person approves them. <https://docs.devin.ai/work-with-devin/advanced-capabilities>

## History

- 2026-12-16 · prototype · three proposals and a clickable prototype of B, from the user's question.
