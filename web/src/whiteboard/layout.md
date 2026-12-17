# A whiteboard's Yjs layout

A **whiteboard** (Artifacts, a built-in canvas kind) keeps its state as a Yjs document, shared like a document's
(`SharedDocuments`: relayed at once, recorded per author as `DocumentEdited`, kept as a snapshot and a tail). This page is
the one place that says how that document is laid out. Three things follow it and must change with it:

- the web side's constants and readers/writers: `web/src/whiteboard/layout.ts`;
- the server's reader: `src/CoWork.Server/Canvas/WhiteboardLayout.cs` (YDotNet, like `DocumentText.cs`), which turns a
  board's state into typed parts (`WhiteboardPart`), for agents (board lines, `BoardLines.cs`);
- the server's writer: `src/CoWork.Server/Canvas/BoardEdit.cs`, which makes an agent's step (`cowork_board_draw`) and its
  undo as one Yjs update from a client id of its own, with the same fields, ids and counters;
- the fixture both sides are tested on: `web/scripts/whiteboard-fixtures.mjs` writes
  `tests/CoWork.Server.Tests/Fixtures/whiteboards/retry-flow.yjs` with `layout.ts` and `retry-flow.json` (what it reads
  back); `WhiteboardLayoutTests` reads the same file on the server and expects the same parts.

The layout's version is **1**. A change that old boards can't be read with gets a new version and a reader for both. Adding a kind
doesn't: readers keep and ignore kinds they don't know, so the image (slice 3, 17 December 2026) was added to version 1.

## The document

| Root type | Name | What it holds |
|-----------|------|---------------|
| `Y.Map` | `parts` | every part of the board, by its id: a `Y.Map` of fields each |
| `Y.Map` | `board` | the board's own fields: `layout` (1), and for each id prefix the highest number given so far (`n`: 4, `b`: 7) |

Nothing else is at the root. A new board is empty: its first part makes `parts`, and the first id given writes `board`.

## Ids: short, stable, said aloud

A part's id is its kind's letter and a number, `s1`, `n3`, `b2`: what an agent names it by in slice 2 (`move n1 into s2`,
`arrow b2 → b3`) and what a person sees cited. An id never changes and is never given to another part on the same board,
even after the part is deleted (the next number comes from `board`'s counter, or from the highest id on the board if
that's higher).

| Kind | Letter | Example | What it is |
|------|--------|---------|------------|
| `section` | `s` | `s1` | a named area that holds what's in it |
| `sticky` | `n` | `n3` | a sticky note |
| `shape` | `b` | `b2` | a box, pill, diamond or ellipse with text |
| `arrow` | `a` | `a4` | a line between two parts that follows them |
| `text` | `t` | `t1` | text on the board |
| `stroke` | `k` | `k1` | a pen stroke ("a drawing" in words) |
| `image` | `i` | `i1` | a picture someone dropped or pasted: an artifact of the board's thread, which the board names |

Two people can give the same id at the same moment (each saw `n3` as the last). Yjs keeps one of the two parts under
`n3`; the browser whose part lost notices (its `Y.Map` is no longer in `parts`) and puts it back under the next free id
(`layout.ts`'s `OwnParts`). The server, writing an agent's step, takes the next id from the board as it is when it
writes; it doesn't yet move a part that lost such a race (the window is the few milliseconds between reading the board
and merging the step).

## A part's fields

Every part is a `Y.Map` with plain values (strings and numbers; never nested types), so the last writer of a field wins
and each field changes alone: Rosa moving a sticky while Sam types in it keeps both.

| Field | Type | Kinds | Meaning |
|-------|------|-------|---------|
| `kind` | string | all | `section`, `sticky`, `shape`, `arrow`, `text`, `stroke` or `image` |
| `by` | number | all | the member who made it |
| `x`, `y` | number | all but arrows | its top left on the board, in board pixels (`y` grows downwards) |
| `w`, `h` | number | all but arrows | its size; for text, what it measured when last edited; for a stroke, its points' extent |
| `text` | string | section, sticky, shape, text, arrow, image | a section's name, a sticky's or shape's text, the text itself, an arrow's label (may be absent), an image's name (its file's) |
| `color` | string | sticky | `yellow` (also when absent), `pink`, `green` or `lilac` |
| `shape` | string | shape | `box` (also when absent), `pill`, `diamond` or `ellipse` |
| `section` | string | sticky, shape, text, stroke, image | the id of the section that holds it; absent when none does |
| `from`, `to` | string | arrow | the ids of the parts its ends follow |
| `fromX`, `fromY`, `toX`, `toY` | number | arrow | where an end is on the board when it follows no part |
| `points` | string | stroke | the pen's points, `"x,y x,y …"`, each relative to the stroke's `x`, `y`, one decimal |
| `artifact`, `version` | number | image | the artifact the image shows and its version (`version` 1 when absent) |

- **Sections hold what's in them.** A part is in the section whose area holds its middle when it's put down, and its
  `section` says so; moving a section moves everything that names it. Sections aren't in sections. An arrow is in no
  section itself: it goes where its ends go.
- **Arrows follow their ends.** An arrow is drawn from the edge of its `from` part towards its `to` part, wherever they
  are now. Deleting a part deletes the arrows that follow it, in the same change; an arrow whose part is gone anyway
  (two people at once) is left out by readers.
- **Drawing order** is by kind (sections, images, strokes, arrows, shapes, stickies, text), then by number: later on top. Images are under
  strokes, so a pen can circle what's in a photo.
- **An image is a reference.** Its picture is an artifact of the board's thread (`POST /api/canvases/{id}/whiteboard/images` makes it, by the
  person who dropped it), so whoever can't see the thread can't open it, and the board's state stays small. The board never holds the bytes.
- **Colours for people** (a stroke's ink, a cursor) come from the member (`by`), never stored: each person has one colour
  everywhere.
- **Unknown fields and kinds** are kept and ignored by readers, so a later slice can add them.
