# Quotes and notes on the canvas

**Status:** prototype · **Contexts:** Artifacts, Conversation · **Updated:** 2026-12-03

**In one line:** people select text on a page, in code or in an opened document, and highlight it, comment on it,
quote it in the thread or ask the agent about it; notes follow their text to the next version.

## Why

To talk about one sentence of an agent's report today, you copy it into a reply and lose where it came from. The agent
then gets either the whole page or nothing.

## What it could look like

1. Rosa selects a sentence in researcher's report and picks "Quote in thread". researcher answers about that sentence.
   It arrives as `<cowork-quote artifact version section note>`, and nothing else from the page goes into the prompt.
2. Sam comments on a paragraph and on lines 51–53 of `src/tax/round.ts`.
3. researcher makes version 3. The notes move with their text. One is placed approximately and says so; one can't be
   placed, stays in the list, and is marked.
4. Code notes act like review comments: they say "outdated" once the branch moves past their lines.

## How it fits CoWork

- **Artifacts** already serves pages on their own origin and adds a script to each. A second small script reports a
  selection to the canvas and paints notes; the agent's HTML isn't touched.
- A note is an event in the thread's stream, with W3C Web Annotation selectors (quote with prefix and suffix,
  position, CSS), the way Hypothesis anchors.
- Agents pull the rest when they want it, with `cowork_notes` and `cowork_read_artifact`.
- Anyone who can see the thread sees its notes.

## New words

- **note** (proposed): a highlight, comment or quote anchored to exact text in an artifact's version.
- **quote** (proposed): a note sent into a thread.

## Unknowns

This is decision 4 of the collaboration plan:

1. **One model for everything** (pages, code, copies of documents), with notes that follow text (recommended), or
   quotes only first. Quotes alone are the first slice either way.

## Where it came from

- The collaboration plan, "Documents and notes" (`mockups/cowork/collab-plan.html`), and its prototype screens
  "Annotate" and "Quote code" (`mockups/cowork/collab.html`). Planned there as slices 1 and 3.

## History

- 2026-11-29 · prototype · in the collaboration plan and prototype.
- 2026-12-03 · moved here.
