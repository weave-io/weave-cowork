# Event model boards

One page per flow, drawn as an event model (AGENTS.md, "Designing with an event model"). Each board goes with a planned
change in the architecture model (`docs/architecture/model/proposals/`). The board shows which commands, events, views
and automations a flow has. The diff shows which parts and contracts change. Each names the other.

| Board | Flow | Planned change | State |
|-------|------|----------------|-------|
| [mention-becomes-a-task.html](mention-becomes-a-task.html) | Rosa mentions @researcher, to its first prompt and her reading the answer | `tasksFromMentions` (applied, removed) | built 15 December 2026 (#159, #167, #173, and the PR that applied it) |
| [canvas-frame-kind.html](canvas-frame-kind.html) | A lead enables Plan, researcher opens a plan, Rosa ticks a step, researcher reads it | `pluggableCanvas` (applied, removed) | built 13 December 2026 (slices 2 and 3) |
| [canvas-service-action.html](canvas-service-action.html) | researcher merges a pull request through a canvas service, after Alex allows it | `pluggableCanvas` (applied, removed) | built 14 December 2026 (slice 5) |
| [canvas-workspace-kinds.html](canvas-workspace-kinds.html) | researcher opens Changes on its worktree and Preview of its dev server; Rosa and Sam see the diff follow its edits and use the running page; its runner stops | `pluggableCanvas` (slice 4) | built 13 December 2026 |
| [access-on-demand.html](access-on-demand.html) | builder needs a repository it doesn't have: it asks, Rosa allows it, it clones and pushes, and the access ends with the task | `accessOnDemand` | decided 13 December 2026, tool scope 14 December 2026; built: git on demand (slice 3) and outside tools (slice 4); the pool's mirror later |
| [version-and-updates.html](version-and-updates.html) | main moves, the single-host updater fails and goes back, Alex sees why; the server starts on a new version; Rosa's runner and pool-01 say theirs | `versionAndUpdates` (applied, removed) | built 14 December 2026 (slices 1 to 3) |
| [connection-packages.html](connection-packages.html) | Alex installs Google Docs and Ledger packages; builder reads a doc after a lookup, asks to change it, and issues credit notes through ledger-service | `connectionPackages` | decided 15 December 2026 (every recommendation), not built |
| [model-providers.html](model-providers.html) | Alex adds Lumen Labs' Anthropic key, makes reviewer a team agent on Claude Code with it, and Rosa reads its answer, the call counted against her thread | `modelProviders` (applied, removed) | built 14 December 2026 (slice 1 of harness sign-in) |
| [writing-together.html](writing-together.html) | Rosa writes the split payments spec and Alex follows her; researcher suggests edge cases and Rosa accepts them; LUM-142 changes in Linear while it's open and Alex brings it in before saving | `writingTogether` (applied, removed) | built 15 and 16 December 2026 (slices 1 to 3, decisions 7, 8, 9 and 12) |
| [everyday-conversation.html](everyday-conversation.html) | Rosa's ✅ resolves reviewer's thread, an edit reaches reviewer, a scheduled message goes out, reviewer sets Rosa a reminder, a direct message becomes a thread | `everydayConversation` (applied, removed) | built 15 December 2026 (slices 1 to 12) |
| [automations.html](automations.html) | checkout-app CI posts a failed deploy as itself, Rosa's automation gives fixer the work for Rosa; a webhook and a schedule start runs; Rosa approves the Friday digest and it posts via the automation | `automations` | agreed 15 December 2026, not built |
| [thread-archive.html](thread-archive.html) | fixer resolves Rosa's thread and its sandbox stops; Rosa archives it; CoWork archives Sam's quiet thread; the volume and Sam's harness session and worktree are freed; the archived thread is still found; Sam continues it in a new thread | `threadArchive` (applied, removed) | built 16 December 2026 (slices 1 to 6) |
| [library.html](library.html) | Rosa resolves a thread and the librarian files its card in a filing round; fixer drafts its own card and the librarian confirms it; Sam asks @librarian for the latest; a redaction withdraws a card | `library` | agreed 16 December 2026; slice 2 built (the librarian role, the built-in librarian, #238); slice 3 built (cards from agents' own threads, the catalogue, #250); slice 6 built (withdraw on removal, Correct card, flagged facts, #260); slices 4 and 5 built (the filing queue, File, Confirm and Skip, topics, what replaces what, topic facts, answers from the catalogue, with the hourly filing rounds, one per audience, #262); slice 7 built (card vectors, #264); built in full |
| [side-conversations.html](side-conversations.html) | Alex talks privately with researcher about Rosa's thread; researcher reads it because Alex can, sees it beside the thread, is told 3 replies are new, and drafts a reply Alex sends as Alex; Rosa sees nothing else | `sideConversations` (applied, removed) | built 16 December 2026 (slices 1 to 5: #240, #245, #244, #255, #248) |
| [memory.html](memory.html) | fixer remembers a trap for Checkout app; Rosa's direct message stays hers; a shared thread starts with only what everyone there may see; a thread off the record; Rosa leaves and her memory goes; a lesson from two projects becomes Lumen Labs' | `memory` (applied; its flows are in `views.c4`) | built 16 December 2026: slice 1 (#241), the harnesses' own memory off (#243), slice 2 (#251), slice 3 (#261), slice 4 (#265, #266 and the knobs' PR) |
| [whiteboard.html](whiteboard.html) | Rosa and Sam draw on Retry flow and Alex follows Rosa; researcher reads the board as text and a picture, tidies Sam's stickies in one step Rosa could undo; Rosa turns a section into a Diagram, names a version and posts it | `whiteboard` | agreed 17 December 2026 (every recommendation), not built |

## How a board is laid out

- **Time runs left to right**, in numbered slices: one step a person would recognise each ("Rosa posts", "The thread
  opens").
- **Lanes, top to bottom:** screens and automations; commands and views; then the events, one lane per bounded context
  (Conversation, Agents, Runners, …), so you can see which context records each fact.
- **Stickies, in event storming's colours:** a screen is white, an automation lilac (with ⚙), an outside system sand,
  a command blue, a view green and an event orange. A tension is pink.
- **Every arrow is one of the four patterns:** a screen to a command to events; events to a view to a screen; events
  to a view to an automation to a command; an outside system to a command. The other answers a command can give
  (WorkRefused beside TaskAccepted) are dashed boxes under it.
- **Under the board:** the tensions it resolves or still has, in CoWork's words with the code they come from, and
  notes on what runs inline. Invented people and data only (Rosa, Alex, researcher, #checkout-app).

## Making one

Copy `mention-becomes-a-task.html`. The board is drawn by the script at the bottom of the page from three lists:

- `lanes`: the label and height of each lane;
- `S`: the stickies: `[id, kind, column, row, title, detail]`, where kind is `ui`, `auto`, `ext`, `command`, `view`,
  `event` or `hot` (a tension). An optional width, height and `true` for a dashed alternative follow;
- `A`: the arrows: `[from, to]`, with `true` for a dashed one.

Change the text under the board, check the page at desktop and phone width in light and dark (Playwright), and add it
to the table above.

When the design is built, its pull request changes the board's eyebrow and the table to "built" and keeps the page as
the record of why.
