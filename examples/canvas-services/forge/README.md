# Forge: a canvas service, and how to write one

Forge shows a **pull request on a forge** beside a thread: its checks, the files it changes, its description and
comments. Agents open one with `cowork_canvas_open`, read it with `cowork_canvas_read`, and act on it with
`cowork_canvas_act`: **merge** (which asks whoever answers for the agent first) and **comment**. It doesn't ship with
CoWork: an admin installs it, and a lead turns it on for a project. Use it as the starting point for your own service.

A frame package (like [Board](../../canvas-packages/board/README.md)) is only static files, and its state is whatever
people and agents write. A **canvas service** is for a canvas that shows something outside CoWork: the outside system
owns the state, and changing it needs that system's credentials. So the package comes with a process of its own, the
canvas service, which reads the outside system, gives CoWork the state to show, and carries out the package's actions
with its own token. That token never reaches CoWork, the frame or the agent.

```
forge/
  package/              the canvas package an admin installs (zip this folder)
    canvas.json         the kind: its input, its state, its view, its actions, and "service": true
    state.schema.json   the JSON Schema every state the service gives must match
    index.html          the page that draws a pull request, from its state
    forge.js, style.css its own files
    icon.svg
  service.mjs           forge-service: the canvas service (Node, @microsoft/signalr)
  stub-forge.mjs        a stub forge to try it against, with pull request 42 on lumen/checkout-app
  package.json
```

## Try it

```sh
cd examples/canvas-services/forge && bun install
node stub-forge.mjs                                    # the stub forge, on 127.0.0.1:5890, token "forge-token"
(cd package && zip -r ../forge-0.2.0.zip .)            # the package an admin installs
```

As an admin, open the server menu, **Canvas packages**, **Install a package**, and choose `forge-0.2.0.zip`. CoWork shows
what it declares (a kind drawn by a service, its actions, which ask) and, once installed, a **one-time code** for
forge-service. Start the service with it:

```sh
node service.mjs --server http://localhost:5880 --code ABCD-1234
```

It trades the code for a token (kept in `.forge-service/`, so later starts need no code) and connects; the package's
row says it's online. A lead turns Forge on in **Project settings**, **Canvases**. Then ask an agent in one of the
project's threads to open pull request 42 on `lumen/checkout-app`, and to merge it.

`FORGE_URL` and `FORGE_TOKEN` point it at another forge that answers the same three calls; `FORGE_POLL_MS` is how often
it reads open pull requests again (5 s).

## canvas.json for a service kind

Everything a frame package's `canvas.json` has (see Board's README), and:

| Field | What it says |
|-------|--------------|
| `view` | `{ "frame": "./index.html", "service": true }`: the frame draws it, the service gives its state |
| `actions` | `[{ "name", "description", "input", "asks" }]`: what agents (and people) may ask it to do. `description` is for agents, and for whoever answers the ask; `input` is the JSON Schema of what it takes (default: an empty object); `asks: true` means an agent's call waits for whoever answers for it (a personal agent's owner; for a team agent, whoever started the thread) |
| `state.initial` | what a canvas shows before the service has answered (Forge: `{}`, drawn as "Asking forge-service…") |

The service's name, as people see it, is the package's id and `-service`: `forge-service`.

## The canvas protocol

The service connects out to CoWork (no open port), with SignalR, to `/hubs/canvas`. The messages are in
`src/CoWork.Contracts/CanvasProtocol.cs`; this is what a service does with them. Staying connected needs nothing from
you: CoWork drops a service it hasn't heard from in 30 s, and every SignalR client pings by itself every 15 s, unless
you change its keep-alive interval (keep it under 15 s if you do).

1. **Enrol, once.** `POST /api/canvas-services/enrol` with `{ code, host }` answers `{ packageId, name, token }`.
   CoWork keeps only the token's hash; keep the token safe, and start with it from then on. A code works once, for
   10 minutes; an admin can get a new one from the package's menu.
2. **Connect and declare, every time.** Connect with the token as the bearer token, then invoke
   `Declare({ protocol: 1, manifest })` with your package's `canvas.json`. It must be the one the admin installed,
   exactly: a service and its package go together. The answer says `ok`, or why not ("update CoWork", "run the service
   that matches the package"). Declare again after every reconnect.
3. **Open** (CoWork asks, you answer): `{ canvasId, kind, input, by, version }` when a canvas of your kind opens, and for
   every open one each time you connect. Answer `{ state }`, the state it should show now. CoWork records it as a
   version by your service if it differs from what the canvas has, against `version`: if you pushed a state while
   answering, your push stands and the answer is dropped.
4. **Act** (CoWork tells you, once per action): `{ canvasId, requestId, action, input, canvas, by, onBehalfOf, allowedBy }`.
   Carry it out with your own credentials, then invoke `Outcome({ canvasId, requestId, ok, text })`: the text is what
   the agent's `cowork_canvas_act` returns. If you drop before you answer, the action fails as "went away", since nothing
   says whether it happened.
5. **PushState** whenever what you show changes (after an action, or because someone changed it in the outside system):
   `{ canvasId, patch, ifVersion }`, a JSON Patch against the version you last had (`[{ "op": "replace", "path": "",
   "value": state }]` replaces it all). The answer is `{ ok, version }`; `stale: true` means someone's version came
   first: make the change against `version`. Only your service changes your kind's state; people and agents use its
   actions.
6. **Close**: `{ canvasId }`, the canvas closed; forget it.

While the service is away, CoWork keeps its canvases with their last state and says "Waiting for forge-service" (after a
30 s grace, so a restart goes unnoticed), and actions asked for meanwhile wait until it's back.

## The page

The frame is a frame package's page: the canvas SDK, the sandbox and the theme are the same (see Board's README). Its
`can.write` is always false: draw the state, and leave changes to the actions. Say what the agent can do, as Forge's
"Actions: merge (asks whoever answers for the agent), comment" line does.
