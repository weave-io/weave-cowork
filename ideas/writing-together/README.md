# Writing together: documents with presence and follow

**Status:** built · **Contexts:** Artifacts, Conversation, Connections, Agents · **Updated:** 2026-12-16

**In one line:** a Document canvas kind that people and agents write in at the same time, with everyone's cursor in
their colour and **follow** (your view goes where someone else's goes, across the thread's canvases), for documents
that start in CoWork, from an artifact, from a repository file or from a Linear or GitHub issue.

## Why

Canvases today are shown to everyone, but changed one at a time: a state change carries the version it expects and a
stale one is refused. That's right for a plan and wrong for two people typing in one sentence. Nobody can see who else
is looking at a canvas, or where, and there's no way to walk someone through one.

## What it could look like

Prototype: `mockups/cowork/writing-together.html`; how it fits and the decisions: `mockups/cowork/writing-together-plan.html`.

1. Rosa opens "Split payments spec" in #checkout-app's thread and types in "Who pays what". Sam has a sentence
   selected in the summary. researcher drafts three edge cases further down, as suggestions.
2. Alex sees their faces in the canvas header, dots on the tabs, a "researcher ↓" pill at the bottom edge and ticks in
   the scrollbar. Alex clicks Rosa's face: a frame in her colour, "Following Rosa · typing in Who pays what". When she
   moves to the Rollout plan and ticks a step, Alex's view goes with her, then back. Scrolling, clicking or Esc stops it.
3. builder edits `src/checkout/split.ts` from checkout-app on `rosa/split-payments` with Sam watching; "Commit to branch"
   commits through the git proxy as CoWork, naming Alex, Sam and builder.
4. LUM-142's description is edited together. Someone changes the issue in Linear meanwhile: the canvas says so, shows
   the change and brings it in before "Save to Linear" is allowed.
5. "Bring everyone here" asks the people in the canvas to follow you; "Show who wrote what" tints text by author.

## How it fits CoWork

Three layers, so it's a foundation for any kind of document:

1. **Presence and follow** in the canvas host, for every canvas kind (the built ones too). Never stored: a view in
   memory, carried by the live hub like voice presence.
2. **Shared state**: a canvas kind may declare its state shared; it's then a CRDT document the server relays and records
   instead of a JSON Patch with an expected version. Later, packages get it through the canvas SDK (the host relays it
   over postMessage, since a frame can't connect anywhere).
3. **The Document kind**: rich text (reads and writes Markdown) and code, one editor per file type; its **source** says
   where it lives and saves to. Sources go through Connections (git proxy, tool gateway) with the project's standing
   access, CoWork as the author naming who edited. No vendor's name in the server: each connection kind knows how to
   read and write its documents.

Agents use `cowork_doc_read`, `cowork_doc_edit` and `cowork_doc_suggest`, which name text by quote, never by offset.
Runners and Sandboxing don't change.

## New words

Settled 14 December 2026 and in AGENTS.md: **document** (a canvas kind written in together; one per source, which fits
the meaning proposed in [documents through connections](../documents-and-connections/README.md)), **source**,
**presence**, **follow**, **suggestion**, **shared state**.

## Decided

The user took all eleven recommendations on `mockups/cowork/writing-together-plan.html` (14 December 2026): edits merge
as a CRDT (Yjs; its .NET bindings are tried first in the build), one `DocumentEdited` per author every couple of seconds,
agents suggest unless a person lets one write directly, follow crosses the thread's canvases, "bring everyone here" for
people, a source changed outside is brought in before saving, Word files and Google Docs or Notion pages read only,
shared state for packages after slice 1, the slices below, and the words.

The planned change was `docs/architecture/model/proposals/writing-together.c4`, applied part by part and removed once built: its
parts are in `contexts/artifacts.c4`, its flows in `views.c4` (`writingTogetherParts`, `followAcrossCanvases`, `agentSuggests`,
`commitToBranch`, `sourceChangedOutside`). Its board is
`docs/architecture/event-model/writing-together.html`.

Slices: **1** presence and follow on every canvas, and the Document kind in CoWork and from artifacts; **2** repository
files; **3** Linear and GitHub issues; then shared state for canvas packages.

- **Where a commit from a document goes (decision 12).** **Decided by the user, 15 December 2026 (decision 12, option C):** "Commit to branch" commits straight to the branch the file came from, as CoWork with the project's standing write access, naming every editor (Co-authored-by); except when that branch is the repository's default branch or a protected branch on the host, where CoWork commits to the thread's own branch (`cowork/<thread>`) and opens a pull request into it. Agents' own pushes keep today's rule (`cowork/<thread>` only). Without standing write access, Commit to branch becomes a request to a lead. Built in slice 2.

## Decided by recommendation, 15 December 2026

The user asked for the rest of the feature to be built without asking them, taking the recommended option where a new
decision came up.

- **Decision 9, how a package declares shared state:** `"state": { "shared": true }` in `canvas.json`, with no schema
  and no initial state (a CRDT merges every change; there's nothing to check it against). A service kind can't share
  its state (its service gives it). The page bundles its own Yjs and speaks updates through the canvas SDK
  (`canvas.shared`); presence for every kind is `canvas.where(position)` and `canvas.onPresence(people)`.
- **The example is an example:** Notes (sticky notes written at once) lives in `examples/canvas-packages/notes` beside
  Board, for an admin to install; it doesn't ship with CoWork.
- **Agents and a package's shared state:** not read out yet (`cowork_canvas_read` says the state is shared); a package
  has no Markdown or text form CoWork could read for them.
- **Slice 3, saving an issue:** it writes only its description, as CoWork, and then leaves a comment
  on the issue naming who edited it ("Edited in CoWork by Rosa and Alex."), rather than writing names into the description. An issue's other
  fields (state, priority, assignee, team) stay the tool's and show read only. A connection kind opens documents by declaring them: a
  package in its `connection.json` (`documents`: the tool that reads one by its id, the one that saves it, the one that leaves a note), GitHub
  in its own kind (the issues API; the app now asks for Issues and Pull requests, read and write). Without "Agents may write" on the team
  (or the repository in the project), Save is a request to a lead, as for commits.
- **Decision 8, a page from a service:** it opens read only (a document card in the thread, its text
  for agents through `cowork_doc_read`, following the page as it changes there) when its package declares the document kind with no tool to
  save it. No package ships with a page kind yet: the Google Docs example package (`examples/connection-packages/google-docs`, #218,
  signed in as CoWork's own Google account) can declare `documents.page` (`docs/read_doc`, no save) once a run against the real Google
  shows what `read_doc` answers; Notion needs a connection service with the company's integration token.
- **Decision 7, Word files:** a Word file an agent shows (`.docx`) is drawn read only in the artifact viewer, as a document, made
  from the file in the browser (mammoth, BSD-2-Clause) and cleaned like any post; it's changed in Word (Download).

## Still open

Nothing.

## Left undone

- Sources are checked every 30 seconds (or when someone asks), not by webhooks from GitHub or Linear.
- A request to a lead (Commit to branch or Save without standing write access) shows in the document's canvas, not in the lead's inbox.
- Linear's issue fields (`status`, `priority/name`, `assignee`, `team`) follow the stand-in, which matches Linear's MCP shapes as probed
  read only; saving to the real Linear hasn't been run.
- No package ships a page kind yet (decision 8 above); agents can't read a package's shared state (decision 9).
- Merged or multi-line table cells; others' live edits inside a suggesting draft.

## Where it came from

- The user, 14 December 2026: multiplayer document editing like Google Docs, with following, for any document (markdown,
  code, Word), from sources such as GitHub and Linear.
- Follow as Figma, VS Code Live Share and Zed do it (the plan page's table). Related ideas:
  [documents through connections](../documents-and-connections/README.md),
  [quotes and notes on the canvas](../quotes-and-notes/README.md), [knowing who's there](../knowing-whos-there/README.md).

## History

- 2026-12-14 · prototype · prototype and decisions page written.
- 2026-12-14 · agreed · the user took all eleven recommendations; planned change and board drawn.
- 2026-12-15 · built (slice 1) · YDotNet 0.7 works on .NET 10 (tried first; typed attributes written through libyrs). Presence and follow on
  every canvas (#199); shared state and the Document kind, new in CoWork and from an artifact's version, with who wrote what and named versions
  (#204); agents' document tools and suggestions, checked live with OpenCode and a real model (#205). Slices 2 and 3 stay agreed; where a commit
  from a document goes is still to be put to the user before slice 2.
- 2026-12-15 · built (decision 9) · canvas packages get shared state and presence through the canvas SDK, the host relaying
  over postMessage; the Notes example uses both.
- 2026-12-15 · slice 1's gaps closed · Markdown tables are edited as tables (prosemirror-tables' nodes, read and written as GFM pipe tables in
  the browser and on the server); a suggestion that spans paragraphs is underlined in each; people have a suggesting mode. Decided by
  recommendation, 15 Dec 2026: suggesting mode is a draft of one's own (the document as it was when they started; others' changes show when they
  leave it), sent as one suggestion quoting the blocks it changed; someone else accepts or rejects it, and its author may withdraw it but not
  accept it; a table cell holds one line of text (as in a pipe table), Enter and Tab go to the next cell.
- 2026-12-15 · built (slice 2, decision 12) · documents from a repository file: Commit to branch straight to its branch as CoWork with
  Co-authored-by, or to `cowork/<thread>` with a pull request for a default or protected branch; changes on the branch noted and brought in (#212).
- 2026-12-16 · built (slice 3, decision 8) · documents from a Linear or a GitHub issue, saved back as CoWork with a comment naming who edited;
  pages read only here (#216).
- 2026-12-16 · built (decision 7) · Word files read only in the artifact viewer (#217).
- 2026-12-16 · built · the proposal applied and removed, its flows in `views.c4`, the board marked built. PRs: #199, #204, #205, #208 (decision 9),
  #212, #213 (slice 1's gaps), #216, #217.
