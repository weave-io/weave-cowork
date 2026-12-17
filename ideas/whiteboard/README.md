# A whiteboard people and agents draw on together

**Status:** built (slices 1 to 4: #285, #288, #290, #289) · **Contexts:** Artifacts, Agents, Conversation · **Updated:** 2026-12-17

**In one line:** a canvas kind that is an infinite, zoomable board where people and agents at once draw freehand and
add stickies, shapes, arrows, text, sections and images, with everyone's cursor and follow; agents read the board, draw
on it, and turn a sketch into a Diagram or a Plan.

## Why

Talking a flow through in a thread is slow when a sketch would do. Today a thread has the Document kind (writing
together), Plan (a checklist), Diagram (a flowchart from Mermaid text) and, if an admin installs it, the Notes example
(a list of sticky notes everyone types in at once). None of them lets Rosa drag a box, draw an arrow to it and circle
the part she means while Sam watches, and none of them lets an agent tidy what she drew. GitHub Noodles ships a
"Doodle" page for this (a corkboard of sticky notes, drawing and shapes beside its documents), and the user asked for
the same in CoWork on 17 December 2026, built like writing together.

## What it could look like

Prototype: `mockups/cowork/whiteboard.html`. Invented data from Lumen Labs.

1. In #checkout-app, Rosa's thread "Retry a declined card" has a whiteboard, **Retry flow**. Rosa draws boxes and
   arrows for the happy path; Sam adds three stickies of what support hears; both cursors move live, each in its
   person's colour, with their name.
2. Alex opens the thread and clicks Rosa's face: **Following Rosa**. Alex's view pans and zooms with hers until Alex
   scrolls, clicks or presses Esc. Rosa can **Bring everyone here**.
3. Rosa asks `@researcher` to tidy the stickies. researcher reads the board as text (sections, stickies, shapes,
   arrows, each with an id), groups the stickies into a section, "What support hears", and lays them out. Its cursor
   is a rounded square, like every agent's face; the change is one step anyone can undo ("Undo researcher's change").
4. Rosa selects the section with her boxes and arrows and picks **Turn into a Diagram**. researcher opens a Diagram,
   **Retry flow**, from it and links it back to the section; the sketch stays as it was.
5. Rosa names a version, "Agreed with support", and posts the section to the thread as a picture, which anyone who sees
   the thread can open.
6. On a phone, Sam opens the board: pinch to zoom, follow Rosa, add a sticky, draw with a finger.

## How it fits CoWork

As an event model. Nearly everything is built already: the whiteboard is a new canvas kind on writing together's
shared state.

| | What | Built? |
|-|------|--------|
| **Commands** | Open canvas (kind: whiteboard), Edit document (one author's Yjs update), Draw (an agent's shapes, from a tool), Undo an agent's change, Name version, Show (an image or a section's picture becomes an artifact), Give work (Turn into a Diagram is an ordinary mention) | Open canvas, Edit document, Name version, Show and Give work are built; Draw and Undo are new |
| **Events** | CanvasOpened, DocumentEdited (per author, batched every couple of seconds; a stored name, kept), the named version's event, ArtifactShown, CoworkToolCalled | all built; a whiteboard's named version needs its own event or a widened DocumentVersionNamed (an implementation choice, not the user's) |
| **Views** | Shared documents (the board's Yjs state), Board outline (the text an agent reads, made from that state when it reads; not stored), What each agent last read (what changed since), Presence (never stored), Canvas history | all built but Board outline |
| **Automations** | The shared documents recorder (batches edits into DocumentEdited) | built |

- **Artifacts** owns the kind, its state, its outline and its versions. **Agents** gets the tools: `cowork_board_read`
  (the outline, and a picture of one section when asked) and `cowork_board_draw` (add, move, group, connect, lay out,
  by id; never by pixel only). They go through the same check as `cowork_doc_read`: an agent reads a board only in a
  thread it may read. **Conversation** gets nothing new: a section posted as a picture is an artifact shown in the
  thread, and Turn into a Diagram is a mention. Runners and Sandboxing don't change.
- **Who sees what:** a whiteboard is a canvas, so everyone who sees the thread sees it, and nobody else. Opened in a
  side conversation or a direct message, it stays there. Cursors and follow are presence: shown live to whoever is on
  the board, never stored. An image put on the board is an artifact of the thread, with the thread's rule. An
  archived thread's boards are read only. Admins see nothing more than anyone else.
- **Tensions, marked:** (1) a whiteboard's edits are recorded as `DocumentEdited`, a document's word for any shared
  state's edit; the stored name stays and is read as "edited". (2) An agent's Draw becomes a Yjs update made by the
  server as a client of its own, as `DocumentAgents` does for an agent writing directly: the decision sits in Artifacts,
  not in the page. (3) If the whiteboard were a package, the server couldn't read its shared state for agents
  (`FrameCanvas` says "it isn't read out to agents"): a missing contract, which unknown 1 is about.

## What the facts say (checked 17 December 2026)

- **Shared state is built and generic:** any kind that declares `"state": { "shared": true }` is a Yjs document the
  server relays, records per author and keeps as a snapshot and a tail (`SharedDocuments.cs`): one edit at most 256 KB,
  a whole state at most 4 MB. Presence (`canvas.where`, `canvas.onPresence`) works on every kind.
- **A package's page can't do some of what a whiteboard needs:** it runs in a frame with `sandbox="allow-scripts"` and
  `connect-src 'none'` (`FrameView.vue`, `CanvasFrames.cs`), so it can't load an image from anywhere, read the
  clipboard, or be told whom you follow (follow reaches the tab, not a place inside the page). It must be a classic
  script, not a module. Its zip is at most 5 MB, 20 MB unzipped. And agents can't read a package's shared state
  (`FrameCanvas.cs`: "it isn't read out to agents").
- **Notes** (`examples/canvas-packages/notes`) is a `Y.Array` of `Y.Map`s (`id`, `text` as `Y.Text`, `by`) with no
  position, size or colour: a list, not a board. It is an example of the canvas SDK, not shipped (decided 15 December
  2026).
- **tldraw 5.7.0** is under the tldraw licence: no use in a production environment without a paid licence key, which
  it checks; it "may collect and transmit usage data", and it can't be made available under another licence. CoWork is
  AGPL-3.0 and self-hosted, so tldraw is ruled out unless every installation buys a key.
- **Excalidraw 0.18.1** is MIT. Bundled with React 19 and `y-excalidraw` as one classic script it is **8.1 MB
  minified, 2.5 MB gzipped**; its fonts are another 14 MB (CJK included), which it loads from esm.sh unless they're
  served beside it. Its Yjs binding, `y-excalidraw` 2.0.12, is a community package with one maintainer, last published
  10 December 2024. Its element JSON is well known to models, and `@excalidraw/mermaid-to-excalidraw` (MIT) turns
  Mermaid into elements. The web app is Vue, so it would bring React with it.
- **Our own**, on Yjs (already in the web app) and `perfect-freehand` 1.2.3 (MIT) for pen strokes: **69 KB minified,
  21 KB gzipped** with Yjs bundled in, so about 10 KB more in the web app. Its shapes are ours, so the server can read
  and write them (YDotNet, as for documents). We build selection, moving, resizing, arrows that follow their ends,
  zoom and touch ourselves.

## New words

Settled 17 December 2026 (unknown 10, option A) and in AGENTS.md.

- **whiteboard** (Artifacts): a canvas kind people and agents draw on together. Noodles says "doodle". "Board" is taken
  by the Board example package (cards in columns), and "canvas" is the thing itself.
- **section**: a named area of a whiteboard that holds what's in it (FigJam's word). Not "frame", which a frame kind
  already means (a package's page in a frame).
- **sticky**: a sticky note on a whiteboard. Not "note", which is a canvas note's (and Notes'), nor memory's.
- **arrow**: a line between two shapes that follows them. Not "connector": Connections bans it.

## Decided

**The user agreed on 17 December 2026** ("This is a great idea, let's build this"), taking all ten recommendations below:
built in and drawn in the app (1A), fresh, with Notes left as the SDK's example (2A), our own engine on Yjs and
perfect-freehand (3A), agents read the board as text and a picture of one section when they ask (4A), agents draw
directly with each change one step anyone can undo (5A), "Turn into" a Diagram or a Plan gives the work to an agent as
a mention (6A), images become artifacts of the thread (7A), canvas history, named versions, PNG and SVG export and Post
to thread (8A), phones look, follow, add stickies and draw (9A), and the words whiteboard, section, sticky and arrow
(10A).

**And on 17 December 2026, decisions 11 to 14** (agents collaborate on the board as people do), taking every
recommendation: one board people see as the drawing and agents read and write as lines with ids, the same lines both
ways (11A); select parts and ask in the canvas's ask box, the reply quoting those parts (12A); agents answer and ask in
the thread, citing parts as chips that take you there, and ring the parts their open questions are about (13A); every
read says who's on the board, where each is looking, what they've selected and what changed since, nothing pushed (14A).

The planned change was `docs/architecture/model/proposals/whiteboard.c4`, now applied and removed (flows `sketchTogether`, `agentTidiesBoard`,
`askAboutSelection`, `sketchToDiagram` and the view `whiteboardParts`, in `views.c4`), and its board is `docs/architecture/event-model/whiteboard.html`. The build
happens in its own Fleet sessions, in slices: **1** the kind with stickies, shapes, arrows, text, sections and the pen,
cursors and follow inside the board, on desktop and phone; **2** agents' `cowork_board_read` (the lines, who's on the board and what changed) and
`cowork_board_draw` (the same lines back) with Undo an agent's change, asking about a selection and agents' cites and questions; **3** the picture for agents, images as artifacts, named versions,
export and Post to thread; **4** Turn into a Diagram or a Plan.

## Unknowns

Each with its options, costs and a recommendation. The user took every recommendation (above).

1. **Built in, or a package?**
   - **(A) Built in, drawn in the app, like Document.** Recommended. The server knows its shapes, so agents can read
     and draw; follow, images and paste work; nothing to install. Costs: it ships with every CoWork, and the canvas
     SDK gains nothing.
   - (B) A built-in package, a page in a frame like Plan and Diagram. Ships with CoWork and stays sandboxed, but the SDK
     needs follow inside the page, images through the host and paste; the server still has to know its shapes.
   - (C) An installable package, like Notes. Proves the SDK, but needs a new contract first: a way for a package to
     declare how its shared state reads out to agents, and how an agent's drawing writes back.
2. **Grow it out of Notes, or start fresh?**
   - **(A) Fresh.** Recommended. Notes stays the SDK's example of shared state, unchanged; nobody has walls to move
     (it isn't shipped).
   - (B) Grow Notes into the whiteboard and retire the example. One less thing, but the SDK loses its smallest example.
3. **Which drawing engine?**
   - **(A) Our own on Yjs, with perfect-freehand for the pen.** Recommended. About 10 KB more in the web app, CoWork's
     look, shapes the server reads and writes. Costs: we build selection, arrows, zoom and touch (about one slice more).
   - (B) Excalidraw (MIT). Most features at once, but 8 MB of script plus 14 MB of fonts, React inside a Vue app, a
     hand-drawn look that isn't CoWork's, and a Yjs binding nobody has published for two years.
   - (C) tldraw. The best editor, but its licence forbids production use without a paid key per installation, and it
     reports usage; not possible for a self-hosted AGPL product.
4. **How does an agent read a board?**
   - **(A) As text, and a picture of one section when it asks.** Recommended. The outline lists sections, stickies,
     shapes and arrows with ids and where they sit ("in What support hears, left of Charge card"); a pen stroke is "a
     drawing" with what it circles or crosses. The picture is drawn by the server from the shapes. Costs: the server
     draws pictures (an SVG made into a PNG).
   - (B) Text only. Cheapest; an agent misses what a scribble means.
   - (C) A picture only. Simple, but the agent can't name a sticky to move it, and pictures cost many tokens.
5. **How does an agent draw?**
   - **(A) Directly, each change one step anyone can undo.** Recommended. Its shapes appear as it makes them, marked
     with its name; "Undo researcher's change" takes the whole step back. A sketch is cheap to change, unlike a spec.
   - (B) As suggestions, as in documents: its shapes ghosted until a person accepts them. Consistent with documents,
     but a board full of ghosts is hard to read.
   - (C) Only inside a section of its own. Safe, but it can't tidy what people drew.
6. **Turning a sketch into a Diagram or a Plan.**
   - **(A) "Turn into a Diagram" or "a Plan" on a selection gives the work to an agent in the thread**, as a mention
     from the person who picked it; the new canvas links back to the section. Recommended: it copes with messy sketches.
     Detail (decided 17 December 2026): the work goes to an agent already in the thread, by default the one that last posted
     there, else the first that joined. With more than one, the menu has a picker ("Gives the work to [researcher ▾]");
     with none, both items are disabled with "No agent is in this thread yet: mention one in the thread first."
   - (B) Only by asking an agent in the thread. Nothing new to build, but nobody knows it can.
   - (C) A converter without a model: boxes and arrows become Mermaid directly. Exact for tidy boxes, useless for
     stickies and scribbles.
7. **Images on the board.**
   - **(A) An image dropped or pasted becomes an artifact of the thread**; the board holds a reference. Recommended:
     same who-sees rule as the thread, no size squeeze.
   - (B) Inside the board's shared state. Simple, but a few photos fill its 4 MB.
   - (C) No images at first.
8. **Versions and export.**
   - **(A) Canvas history as built, named versions as for documents, export as PNG or SVG made in the browser, and
     "Post to thread" for a section.** Recommended.
   - (B) Canvas history and PNG export only.
9. **Phones.**
   - **(A) Look, follow, add and edit stickies, draw with a finger.** Recommended. Sections, arrows and selecting many
     wait for a wider screen.
   - (B) Look and follow only.
   - (C) Everything, cramped.
10. **The words.** Whiteboard, section, sticky, arrow (above).
    - **(A) whiteboard, section, sticky, arrow.** Recommended.
    - (B) "doodle" for the kind, as Noodles says. Playful, but it undersells a working board.
    - (C) "sketch" for the kind. Short, but it's also what you draw on it.

### Agents collaborate on the board as people do (decided 17 December 2026, every recommendation)

The user, after agreeing: agents must collaborate with people on the board and read it, in a format that works for
both. People mostly use the drawing; agents must see what's on it and what's happening, so a person can ask "what can
you infer?" and the agent can ask targeted questions, to plot out new ideas and concepts. Four new unknowns:

11. **One format for people and agents.**
    - **(A) One board, stored as shapes with meaning; agents read and write it as lines with ids** (`sticky n3 (Sam)
      "…" in s2`, `arrow b2 → b3 "after 3 tries"`). The same lines go back through `cowork_board_draw`, as Mermaid does
      for a Diagram; every person's change shows in it at once. Recommended, decided.
    - (B) The shapes as JSON. Exact, but mostly coordinates: more tokens, and grouping is hard to see.
    - (C) Mermaid-like text only. Familiar to models, but it can't say stickies, sections or places.
12. **Pointing an agent at parts.**
    - **(A) Select parts, then ask in the canvas's ask box**: the reply quotes the board with the selected ids, as a
      reply already quotes a canvas (`Dispatcher.Wrap`'s quote). Recommended.
    - (B) Only a mention in the thread; the agent guesses which stickies you mean.
13. **How an agent points back and asks.**
    - **(A) In the thread, citing parts as chips that take you to them**; the parts its open questions are about are
      ringed in its colour with a question mark until someone answers. Recommended.
    - (B) As stickies on the board with an arrow to the part: where the work is, but crowded, and nobody is told.
    - (C) Both, the agent choosing.
14. **What an agent sees of what's happening** (rule 3: agents pull).
    - **(A) Each read says who's on the board now, where each is looking and what they've selected, and what changed
      since it last read, by whom.** Presence is read live, never stored, and only in a thread the agent may read.
      Recommended.
    - (B) The board only, no presence.
    - (C) Push every change into the agent's harness session: always current, but costly, and against rule 3.

Not unknowns, because they follow from what's built: everyone who sees the thread sees its whiteboards; cursors are
presence and never stored; agents read only boards in threads they may read; an archived thread's boards are read
only.

## Next to it

Siblings started from the same Noodles review: "an idea's own space, rough to agreed" (a whiteboard would be one of its
pages), "plan steps that become work" (a Plan made from a sketch then has steps given to agents) and "agents read
content, never instructions" (a sticky is content, never an instruction: the outline is marked as content, as
`cowork_canvas_read` already marks what it returns). This idea doesn't design their parts.

## Where it came from

- Came from: GitHub Noodles (15 Dec 2026). The user, 17 December 2026: "a collaborative whiteboard. Similar to our
  multiple document editing, have a new canvas type or a new canvas plugin that is essentially like a whiteboard."
  Noodles' Doodle page: a corkboard with sticky notes, drawing and shapes (`~/source/industry-kb/sources/2026-12-15-github-noodles-technical-preview.md`).
- Built on [writing together](../writing-together/README.md) (shared state, presence, follow, decision 9) and the
  canvas packages (`mockups/cowork/canvas-plan.html`; `examples/canvas-packages/notes`).
- Others: FigJam (sections, stamps), Miro (frames), Excalidraw and tldraw (the engines above).

## History

- 2026-12-17 · prototype · idea, facts (engines bundled and measured, the frame's limits read from the code) and the
  prototype `mockups/cowork/whiteboard.html` written.
- 2026-12-17 · agreed (1 to 10) · the user took all ten recommendations ("let's build this"); planned change and board drawn, the
  words added to AGENTS.md.
- 2026-12-17 · prototype (11 to 14) · the user asked that agents collaborate on the board as people do; four new unknowns
  and prototype steps 6 and 7 (ask about a selection; the agent answers citing parts and asks back).
- 2026-12-17 · agreed (11 to 14) · the user took the four recommendations; planned change and board extended.
- 2026-12-17 · built · four slices, each its own PR: the kind, people drawing together with cursors and follow, on desktop
  and phone (#285); agents read, draw, cite and ask on the board, with Undo an agent's change (#288); images, a picture for
  agents, named versions, PNG and SVG export and Post to thread (#290); Turn into a Diagram or a Plan, a mention that the
  canvas made from it links back to (#289). The planned change is applied and removed.
