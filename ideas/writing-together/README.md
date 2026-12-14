# Writing together: documents with presence and follow

**Status:** prototype · **Contexts:** Artifacts, Conversation, Connections, Agents · **Updated:** 2026-12-14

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
Runners and Sandboxing don't change. The planned change in the architecture model follows once decisions 1, 2 and 10
are made.

## New words

Proposed, none settled: **document** (a canvas kind written in together; one per source, which fits the meaning
proposed in [documents through connections](../documents-and-connections/README.md)), **source**, **presence**,
**follow**, **suggestion**, **shared state**.

## Unknowns

Eleven, each with options, costs and a recommendation, on `mockups/cowork/writing-together-plan.html`: how edits merge
(recommended: Yjs, with its .NET bindings not tried yet), what's recorded as an event, how agents change a document,
how far follow reaches, "bring everyone here", changes at the source, Word files, Google Docs and Notion, shared state
for packages, the order of the slices, and the words.

## Where it came from

- The user, 14 December 2026: multiplayer document editing like Google Docs, with following, for any document (markdown,
  code, Word), from sources such as GitHub and Linear.
- Follow as Figma, VS Code Live Share and Zed do it (the plan page's table). Related ideas:
  [documents through connections](../documents-and-connections/README.md),
  [quotes and notes on the canvas](../quotes-and-notes/README.md), [knowing who's there](../knowing-whos-there/README.md).

## History

- 2026-12-14 · prototype · prototype and decisions page written.
