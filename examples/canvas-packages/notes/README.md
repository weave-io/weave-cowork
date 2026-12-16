# Notes: a canvas package with shared state and presence

Notes is a wall of sticky notes beside a thread that everyone in it writes in at the same time: each sees the others'
typing as it happens, and the note each of them is in is ringed in their colour, with their name. Like
[Board](../board/README.md) it doesn't ship with CoWork: an admin installs it and a lead turns it on for a project. Read
Board's README first for what a package is; this one shows the two things Board doesn't use.

```
notes/
  canvas.json        "state": { "shared": true }: no schema, no initial state
  src/notes.js       the page's script, which bundles Yjs
  notes.js           the built script index.html loads (bun run build)
  index.html, style.css, icon.svg
  package.json       for building only: yjs and the build script
```

## Shared state

`"state": { "shared": true }` makes a canvas's state a Yjs document instead of JSON that changes by patches. CoWork has
no schema to check it against: it merges everyone's changes (that's what a CRDT is for), relays each to everyone else
who sees the thread at once, and records them per person every couple of seconds. The page keeps its own copy of the
document, so it bundles Yjs (a page can't load anything from the network):

```js
const canvas = await cowork.connect()
const doc = new Y.Doc()
Y.applyUpdate(doc, canvas.shared.state, 'cowork')                       // the whole state now
canvas.shared.onUpdate(u => Y.applyUpdate(doc, u, 'cowork'))            // everyone else's changes
doc.on('update', (u, origin) => { if (origin !== 'cowork') canvas.shared.update(u) })   // this page's own
```

Each note is a `Y.Map` with a `Y.Text`, and a textarea's change becomes the smallest edit to it (what's the same at the
start and the end stays), so two people typing in one note both keep what they typed. One update is at most 256 KB, and
a canvas's whole state at most 4 MB.

## Presence

```js
canvas.where({ note: 'n3' })                     // the note this person is in; null when none
canvas.onPresence(people => ring(people))        // everyone else: { id, handle, name, agent, colour, position }
```

CoWork shows the same people in the canvas header, on the tab and on the canvas's card, and anyone can follow them.

## Build and install

```sh
cd examples/canvas-packages/notes && bun install && bun run build
cd .. && zip -r notes-0.1.0.zip notes -x 'notes/node_modules/*' 'notes/src/*' 'notes/package.json' 'notes/bun.lock' 'notes/.gitignore'
```

Then install the .zip as an admin (the server menu, **Canvas packages**) and turn Notes on in a project's **Canvases**.
An agent opens a wall with `cowork_canvas_open` (`{ "kind": "notes", "input": { "name": "Launch retro" } }`).
