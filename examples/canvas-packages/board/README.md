# Board: a canvas package, and how to write one

Board is a **canvas package**: cards in columns, shown beside a thread and shared by everyone who sees it. Agents open
one with `cowork_canvas_open`, people move cards in it, and agents read the moves with `cowork_canvas_read`. It doesn't
ship with CoWork: an admin installs it, and a lead turns it on for a project. Use it as the starting point for your own.

A package is a folder of static files. Nothing in it runs on the server: CoWork checks what it declares, keeps the
canvas's state and versions, and shows the package's own page in a sandboxed frame.

```
board/
  canvas.json         what the kind is: its id, its input, its state, its page
  state.schema.json   the JSON Schema every state must match
  index.html          the page that draws a board
  board.js, style.css its own files, loaded by the page
  icon.svg            its icon in CoWork's screens (optional)
```

## canvas.json

| Field | What it says |
|-------|--------------|
| `id`, `version` | a short lower-case name (`board`) and a version like `0.3.0`. The id is the kind's id too |
| `title`, `summary`, `publisher` | its name for people, one line about it (project settings), and who made it |
| `description` | written **for agents**: what it's for, what to open it with, and how to change it. `cowork_canvas_kinds` gives it to them word for word |
| `input`, `key` | the JSON Schema of what a canvas opens with, and a JSON Pointer into it: the same key in a thread is the same canvas (opening "Launch board" twice gives one board) |
| `state` | `{ "$ref": "./state.schema.json", "maxBytes": …, "initial": … }`: the schema every state must match, its largest size (at most 1 MB) and the state it starts with; or `{ "shared": true }`: a Yjs document people write in at once (see the SDK below) |
| `view` | `{ "frame": "./index.html" }`: the page that draws it |
| `icon` | an SVG in the package, at most 16 KB, drawn in the text's colour |
| `reads` | what it may be handed from the thread: nothing by default, or `["artifacts"]` |

CoWork checks a **subset of JSON Schema** (`type`, `enum`, `const`, `properties`, `required`, `additionalProperties`,
`items`, `minItems`, `maxItems`, `uniqueItems`, `minLength`, `maxLength`, `pattern`, `minimum`, `maximum`, and `$ref` to
`#/$defs/…`). A schema that uses anything else is refused when the package is installed, so nothing goes unchecked.

## The page and the canvas SDK

CoWork puts the canvas SDK into the page's `<head>` before your scripts run, so `cowork` is there:

```js
const canvas = await cowork.connect()          // { input, state, version, me, theme, can, canvas }
draw(canvas.state)
canvas.onState((state, version, by) => draw(state))      // anyone's change, at once
await canvas.write(patch, { ifVersion: version })        // a JSON Patch against the version you drew
canvas.reply('Move "Price page copy" to Done?')          // into the ask box under the canvas; the person sends it
canvas.attention('2 cards need you')                     // a dot on the canvas's tab
```

- **Write patches, not whole states**, against the version on screen. If someone changed the canvas since, the write is
  refused with `{ stale: true, version, state }`: draw that state and make the change again there. Board first `test`s
  that the card it moves is still at that place.
- **`can.write` is false** for an older version, a closed canvas, or a package that was removed: draw it read-only.
- **Presence**, for any kind: `canvas.where({ card: 'c3' })` says where this person is in the page (any JSON, at most 2
  KB; `null` for nowhere in particular), and `canvas.onPresence(people => …)` gives everyone else on this canvas, each
  `{ id, handle, name, agent, colour, position }`, to draw where they are in their own colour. CoWork shows the same
  people in the canvas header and lets anyone follow them; it never records where anyone was.
- **Shared state**: a kind that people write in at the same time (text, a whiteboard) declares `"state": { "shared":
  true }` instead of a schema. Its state is then a [Yjs](https://yjs.dev) document the page keeps itself, bundled with
  it, and `connect()` gives `canvas.shared`: `shared.state` (the whole state, a Yjs update), `shared.onUpdate(u => …)`
  (everyone else's changes) and `shared.update(u)` (this page's own). CoWork merges and relays them, and records them
  per person every couple of seconds. There's no `write` or `onState` for it, and agents can't read it yet. The
  [Notes example](../notes/README.md) is one.
- **The theme** arrives before the first paint as CSS variables on `:root` (`--text`, `--muted`, `--card-bg`,
  `--border`, `--accent` …) and `data-theme="dark"` or `"light"`. Give defaults for both, as `style.css` does.

## The sandbox

The page runs on CoWork's artifact origin in a frame with `sandbox="allow-scripts"` and `connect-src 'none'`: it can't
reach the network, CoWork's API, cookies or other canvases. Its only way out is the SDK, which talks to the canvas host
beside it; the host acts with the person's own sign-in and CoWork checks every change against the state schema. Load
only files from the package itself, by relative paths. Nothing in the package is a secret.

## Install it

Zip the folder (the zip may hold `canvas.json` at its root, or the one folder that has it):

```sh
cd examples/canvas-packages && zip -r board-0.3.0.zip board
```

As an admin, open the server menu, **Canvas packages**, **Install a package**, and choose the .zip. CoWork shows what
`canvas.json` declares, or what's wrong with it, before anything is installed. Then a lead of a project opens **Project
settings**, **Canvases**, and turns Board on. Its agents see it in `cowork_canvas_kinds` from then on.

To change a package, raise its `version`, remove the old one and install the new one. Removing a package takes its kind
out of every project; canvases already open keep their last state, read-only.
