# Memory: what agents carry from one thread to the next

**Status:** built (slices 1 to 4 and the harnesses' own memory off: #241, #243, #251, #261, #265, #266 and the knobs' PR) · **Contexts:** Agents, Runners, Projects, Conversation, Identity · **Updated:** 2026-12-16

**In one line:** agents remember short lessons and people's preferences as they work, in layers (yours, the agent's,
the project's, a private channel's, the company's), and every harness session starts with the layers that apply to it.

Prototype and proposals: [`mockups/cowork/memory.html`](../../mockups/cowork/memory.html) (three proposals, then
privacy, proposal B clicked through in 13 steps with Play; switch between Alex, Rosa and Sam; the knobs; the decisions).

## Decided (16 December 2026)

The user agreed to **proposal B, layered memory, with every recommendation** below (decisions 1 to 10) and the words
memory, told, learned and off the record. Privacy, as written below, is the cornerstone. The planned change
(`memory`) is applied and its flows are in `docs/architecture/model/views.c4`; its board is `docs/architecture/event-model/memory.html`.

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
  Since decision 8 was built (16 December 2026), a sandbox's harness has its own memory off: Claude Code's auto memory
  (`CLAUDE_CODE_DISABLE_AUTO_MEMORY`, `HarnessProfiles.cs`) and OpenCode's home memory (`experimental.home_memory`,
  `GatewayConfig.cs`). A personal agent's harness is left alone, and its boundary says it may keep a memory of its own.
- Skills reach sandboxes as files (`HarnessSkills.Install`) and through CoWork's MCP server (`cowork_design_guide`).

## Privacy: the cornerstone

The user, 16 Dec 2026: strict controls, so that nobody can see another person's memories, private conversations or
direct messages. These are rules the server enforces, not knobs and not instructions an agent is trusted to follow.
Rule 3 matters most: **anyone who can talk to an agent can ask it what it was told, and everyone who sees a thread reads
what it answers there**, so a memory may only be loaded, and a channel only read, where all of them could see it anyway.

1. **Your memory is yours.** Only you see, edit or export it. Admins can't read it, count it or export it; no tool reads
   another person's memory. Deleted when you leave.
2. **Shown only to people who could see its source**, on every page and in every list.
3. **Loaded only where everyone who can talk to the agent, or see what it writes there, may see it.** Your memories go into
   a harness session only when you're the only person in it, unless you mark one "fine in shared threads" (off by default)
   and you gave the work. The same holds for what an agent reads with its tools (decided 16 Dec 2026): an agent only its
   owner can talk to still writes where everyone in the channel reads it.
4. **Direct messages stay direct.** A lesson from your direct message with an agent goes to your own memory; from a group
   message, to that group's. Never to a project or Lumen Labs; an agent never learns from a conversation it isn't in.
5. **Agents carry nothing between projects.** A lesson is saved where it was learned; an agent's own memory holds only
   what whoever answers for it told it.
6. **Nothing silent.** Every save to your memory shows to you, with Undo; others don't see that it happened. You can see
   every thread your memories were used in.
7. **Forget means gone.** The text is deleted, including from the event store: the event keeps that something was
   forgotten, never what (the text lives outside the stream, or is encrypted per person and the key dropped).
8. **No secrets.** A save that looks like a key, token or password is refused.

What's left: in a shared thread, an agent's replies can follow a preference you marked "fine in shared threads"; that's
why the mark is per memory and off by default.

**Side conversations** ([side-conversations](../side-conversations/README.md), agreed 16 Dec 2026) are stored as your
direct message with the agent, so what an agent learns in one goes to your own memory. There the agent may read a thread
in a channel you see and it doesn't, so a personal memory keeps its sources (the channels it was learned from), and even
one marked "fine in shared threads" is loaded only where everyone who can talk to the agent may see those channels.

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
3. Next morning Sam gives fixer new work. It starts with 10 memories (Lumen Labs, Checkout app, its own, one of Sam's
   he marked fine in shared threads); anyone in the thread can open "What fixer started with", but only Sam sees his.
4. When Rosa gives reviewer work in a shared thread, only the memory she marked "fine in shared threads" comes along.
5. In the private #payments-incident, what fixer learns is kept for that channel only.
6. In her direct message with fixer, Rosa says she's dyslexic. It goes to her own memory, never a project, and is used
   only where she's alone with an agent.
7. "Remember we chose Tallyrate" is a decision: fixer offers Record as decision (the library) and remembers only a
   pointer to it.
8. A thread off the record saves nothing new.
9. Checkout app's memory page: told and learned, days of use left, learned again and kept longer, a pointer into the
   library.
10. Payments API asks for a lead's OK; researcher's memory waits for Rosa.
11. Sam's own memory: where each was used, the shared-threads switch, export, forget everything.
12. A lesson learned in two projects; Alex makes it Lumen Labs'.
13. The knobs, where each lives.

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
| May save what it learns | admin or owner | yes · no (where it saves is always where it learned it) |
| What agents learn about me | the person | ask me first · keep with Undo · never |
| Fine in shared threads | the person, per memory | off · on (only in threads they start) |
| Off the record | whoever started the thread, or a lead | off · on |

Always true, not knobs: everything under Privacy; anyone in a thread can see what each agent started with, except other
people's own memories (not even how many); 400 characters each, capped per layer.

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
4. **Personal memory in shared threads (privacy).** **Only memories the person marks "fine in shared threads", only in
   threads they start (recommended)**; never (strictest: "three findings at most" never reaches a team review); all of
   them when they gave the work (weaker: anyone in the thread could ask the agent).
5. **Lessons from private channels and direct messages (privacy).** **Kept where they were learned: the channel's, your
   own, the group message's (recommended)**; not saved at all; saved to the project with a person's OK (the person could
   be pressed into it).
6. **Save straight away or suggest.** **Straight away with Undo, with a project knob for suggestions (recommended)**;
   always suggestions (Devin's way); always straight away (Fleet's way).
7. **How long a learned memory lasts.** **Fleet's: 7 days of use, doubling, up to 56 (recommended)**; Copilot's 28 days;
   until forgotten.
8. **The harnesses' own memory** (Claude Code's auto memory, files an agent writes in its agent folder). **Turn it off in
   sandboxes and tell personal agents' owners (recommended)**; leave it (a second, invisible memory per agent and
   project); read it in once, then turn it off.
9. **Compliance and personal memory (privacy).** **Left out of admin exports and audits; only the person exports theirs;
   leaving deletes them (recommended)**; included in a legal-hold export readable only by a named compliance role (the
   enterprise admin idea), never by admins in the app; kept 30 days after someone leaves.
10. **Words.** **"memory", told and learned, off the record (recommended)**; "note" as in Fleet (and rename the canvas's
   notes); "lesson" and "preference".

## What it would take (B)

1. **Project and agent memory** (Agents, Runners): told and learned, loaded at the start, saved with Undo, the memory
   page. *"fixer learns the migration trap in one thread and walks around it in the next."*
2. **Your own memory and direct messages** (Agents, Identity, Conversation): "from now on" saved to you, loaded only
   where you're alone with the agent or marked shared, ask-me-first, forget that deletes.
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
- 2026-12-16 · agreed · proposal B with every recommendation; planned change and board drawn.
- 2026-12-16 · prototype · privacy made the cornerstone (the user): rules enforced by the server, the "anyone who can
  talk to the agent can ask it" rule, direct messages, agents' own memory told only, compliance as a decision.
- 2026-12-16 · building · slice 1 built: project and agent memory (cowork_remember, cowork_forget, the save's card, What it started
  with, the Memory page); lessons from private channels, group and direct messages are refused until slices 2 and 3.
- 2026-12-16 · building · decision 8 built: the harnesses' own memory off in sandboxes (Claude Code's auto memory; OpenCode's
  home memory, already off in its releases and pinned off); an own image's harness keeps whatever it keeps on the thread's
  volume; personal agents' boundaries say their harness may keep a memory of its own, outside CoWork.
- 2026-12-16 · building · slice 2 built: your own memory and direct messages. What someone tells an agent goes to their own memory
  (`for: project` for a rule for everyone); everything learned in a direct message (side conversations included) goes to that person's,
  with its sources, waiting for them by default (Ask me first; Keep with Undo; Never). Texts live in `memory_texts`, outside the event store;
  Forget deletes them (secure delete) and can't be undone. Who can talk to it decides every layer: a person's memories load whole only in their
  direct message, else only those marked fine in shared threads, in work they gave, where everyone may see the sources. Memory › Yours, the
  private cards in a thread, Export mine, Forget everything about me, and forgetting a person who leaves. Memory tool calls are kept out of the
  thread's rows and the audit. A team agent's direct message in a project starts with that project's memory (its one person sees it).
- 2026-12-16 · building · slice 3 built: private channels, group messages and off the record. A lesson learned in a private channel, a channel
  not everyone in its project may see, or a group message goes to that channel's own memory (`memory-channel-{id}`), whatever the agent asked
  for; it's seen only by the people who may see the channel now (someone who leaves it, or an admin outside it, gets 404), and loaded only in
  that channel's threads when everyone who can talk to the agent may see it. Its texts are kept out of the event store like a person's, in
  `memory_texts`, so forgetting one deletes it and nobody who left the channel can read it back from history. Move goes only to a layer whose
  people may all see where the memory came from, so a private channel's memory never moves into its project (the card offers the project as
  "not allowed from here"). Off the record (Conversation): `ThreadOffTheRecord` and `ThreadOnTheRecord` in `thread-{root}`, by whoever started
  the thread or a lead; Remember refuses there and says why, and agents still start with what they knew; a banner at the top of the thread, a
  pill in its header and an item in its ⋯. Memory › a tab for each private channel or group message you're in that has memories.
- 2026-12-16 · building · slice 4a built: Lumen Labs' memory and promotion. The server's own layer (`memory-server`, 20 at most) is seen by
  everyone and loaded in every harness session (Who can talk to it allowing); only admins add, keep, edit or forget one. What waits for them is
  shown only to admins: an agent's lesson from a public channel outside any project (no longer refused), anyone else's Move into it (a person's
  text stays out of the events until an admin keeps it, and Forget everything about me deletes it), and the automation "a lesson learned in two
  projects" (word overlap, as Fleet), which Alex makes Lumen Labs' (Keep, replacing both project memories) or keeps in the projects (it isn't
  suggested again). Keep works in every layer that has suggestions. Move goes into Lumen Labs' and a person's own memory too, never from a
  private channel's or a group message's into Lumen Labs'. Restore and Undo after a Move use the right streams (#265).
- 2026-12-16 · built · slice 4b built: the knobs and recall. Settings › Memory has the server's (admins: on, paused, off and forget; the layers in
  use, where turning one off forgets it and deletes its texts; the budget, 1,000, 2,000 or 4,000 tokens; 7 days of use doubling, 28 days, or until
  forgotten), a project's (leads: agents' memories straight away, as suggestions a lead keeps on the memory page, or not saved; anyone or leads
  only edit and forget) and an agent's (whoever answers for it: the layers it starts with; whether it may save). Everyone sees them; nothing there
  shows or counts anyone's memories. Over the budget, the rest is listed by title, and `cowork_recall` reads one that What a harness session starts
  with allows for that thread. Activity lists a runner, or for admins a sandbox image, from before memory. The planned change is applied.
