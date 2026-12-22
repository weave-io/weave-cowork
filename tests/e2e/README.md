# End-to-end checks

These checks run the real thing, on the dev machine and in CI: a scratch server, people signed in through Dex, a real
runner, and a **scripted harness** in place of a model. The harness speaks ACP like any other and calls CoWork's tools
for real, through the MCP server the runner gives it. Each check waits on signals (a row, a selector, an answer) and
never on the clock.

| File | What it is |
|------|------------|
| `canvas.mjs` | the canvas: Rosa starts a thread, Sam watches; an agent shows a page, a document and a table, then opens a plan, which Rosa ticks and the agent reads again, then shows a `.mmd` file (drawn by Diagram as its viewer) and opens a Diagram of its own. It writes screenshots, dark and light, to `docs/screens/canvas/` |
| `canvas-packages.mjs` | canvas packages: Sam (an admin) installs the Board example (`examples/canvas-packages/board`) through Canvas packages, after seeing what its canvas.json declares; Alex, a lead, turns it on for Checkout app; Rosa, a contributor, can't. Then researcher (Alex's personal agent) opens a board in Rosa's thread, Rosa moves a card in its frame, Sam sees it, and researcher reads what moved. Screenshots, dark and light, to `docs/screens/canvas/` |
| `canvas-workspace.mjs` | the workspace canvases: Checkout app has a repository (a scratch checkout-app), and researcher (Alex's personal agent) edits its worktree in Rosa's thread and opens Changes, which opens by itself for Rosa; Sam opens its card. A later edit shows for both without a reload; researcher reads Changes. Then it starts a small dev server with hot reload in the workspace and opens Preview: Rosa and Sam each get the running page at their own signed address on `*.localhost`, a page edit reloads both by itself (its WebSocket through the relay), and researcher reads Preview. Then its runner stops and both canvases say they're waiting for researcher's runner. Screenshots, dark and light and on a phone, to `docs/screens/canvas/` (`PORT` 5886) |
| `canvas-services.mjs` | a canvas service: Sam installs the Forge example (`examples/canvas-services/forge`), sees that its kind is drawn by a service and that merge asks, and gets forge-service's one-time code; forge-service (started here against `stub-forge.mjs`) enrols and connects. researcher (Alex's personal agent) opens PR 42 in Rosa's thread and, asked to merge it, calls `cowork_canvas_act`: Alex gets Allow and Deny, Rosa sees it waiting for Alex; Alex allows, forge-service merges it and pushes the new state, and the tool returns "Merged pull request 42 into main." Then forge-service stops: the canvas says "Waiting for forge-service", a comment researcher asks for waits, and runs once it's back. Screenshots, dark and light and on a phone, to `docs/screens/canvas/` (`PORT` 5885, `FORGE_PORT` 5895; `bun install` in the Forge's folder first) |
| `settings.mjs` | Settings, one page beside the rail: Alex (an admin) opens it from the rail, finds pools and the sandboxes' times under Agents › Where agents run, opens every section as a page and goes back to the channel Alex was in ("← Lumen Labs", Escape). The server menu keeps its quick actions and Settings; a project's gear, its old `/p/<id>` and the return from connecting a service land in Settings. Rosa, who isn't an admin, sees only what she could open before; on a phone the list comes first, then a page with a back button. No runner. Screenshots, dark and light and on a phone, to `docs/screens/settings/` (`PORT` 5883) |
| `server-menu.mjs` | the server menu: Alex (an admin) and Rosa open it, dark and light, with the server answering the widest version a build can have ("30 May 2030 · 0404040"), and the version line at its bottom shows all of it, at rest and just after copying. No runner. Screenshots to `docs/screens/version-and-updates/` (`PORT` 5884) |
| `runner-versions.mjs` | runners and pools say their version: a real pool (`cowork-runner pool connect`, under gVisor) and a real runner from this build connect, with two stand-in runners: one saying an older build (2 Dec 2026, a workspace view without Preview's actions) and one saying nothing, as a runner from before versions. Alex sees each in Where agents run (same as the server, older with what it stops and who updates it, doesn't say its version), and Rosa sees the same in her agent's activity. Needs podman and runsc, so it runs on the dev machine, not in CI. Screenshots, dark and light and on a phone, to `docs/screens/version-and-updates/` (`PORT` 5884) |
| `updates.mjs` | updates (Hosting): the single-host script (`deploy/single-host/cowork-host.sh`, sourced with its build and systemd stubbed) reports to a scratch server with the token the server wrote; Alex (an admin) sees each state of Updates, the bar and the dots come and go by themselves, and Rosa sees none of it and is refused the view. Screenshots, dark and light and on a phone, to `docs/screens/version-and-updates/` (`PORT` 5886) |
| `search-documents.mjs` | documents and artifacts in search (Library, slice 1): researcher shows "Packaging tiers compared" in Rosa's thread in #pricing and Rosa names a version of "Pricing and packaging v3" there; Alex names "Partner packaging" in a private #leads. Sam's search for "packaging" lists the document and the artifact under Documents, before Threads, and not Alex's; only Alex finds "wholesale"; ↓ goes through the documents first, and opening one goes to its thread with it open. Screenshots, dark and light and on a phone, to `docs/screens/library/` (`PORT` 5884) |
| `cites.mjs` | cites in an ordinary thread: researcher (Rosa's personal agent) cites Sam's reply in the same thread, a post in #payments and one in Rosa's private #leads. Rosa sees three chips that name who wrote each; the first lights the reply, the second opens #payments' thread at the post. Sam sees "post N" for the one in #leads, which opens nothing, and the server tells Sam no more. The thread's outcome shows its cite as a chip too. Screenshots, dark and light and on a phone, to `docs/screens/cites-in-threads/` (`PORT` 5889) |
| `scripted_canvas_agent.py` | the scripted harness: each prompt names a scenario as `canvas:<name>` (`show-page`, `show-document`, `show-table`, `open-plan`, `read-plan`, `show-diagram-file`, `open-diagram`, `open-board`, `read-board`, `open-changes`, `edit-tests`, `read-changes`, `start-preview`, `edit-page`, `read-preview`, `preview-act`, `open-pr`, `merge-pr`, `comment-pr`, `read-pr`, `show-packaging`, `cite`, `resolve-citing`); `turn.edit(path, text)` writes a file as an edit tool does, with a tool row |
| `scratch.mjs` | a scratch server and runner on `PORT`, in `~/.cache/cowork-e2e-<name>-<port>`, with logs there |

## Run it

```sh
(cd web && bun install && bun run build)          # the server serves the built web app
dotnet build src/CoWork.Server && dotnet build src/CoWork.Runner
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas.mjs
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-packages.mjs   # PORT defaults to 5887
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-workspace.mjs   # PORT defaults to 5886
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/server-menu.mjs        # PORT defaults to 5884
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/settings.mjs           # PORT defaults to 5883
(cd examples/canvas-services/forge && bun install)
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-services.mjs    # PORT defaults to 5885
```

`PORT` (default 5888), `SHOTS_DIR` (default `docs/screens/canvas/`) and `COWORK_CONFIGURATION` (default `Debug`; CI
uses `Release`) change where it runs and what it writes. Dex starts in podman as for the live checks
(`tests/live/lib.mjs`); `DEX_RUNTIME=docker` uses docker instead, as CI does.

In CI the job **Canvas end to end** runs it on any pull request that touches the canvas, and uploads the screenshots and
the server's and runner's logs as the `canvas-end-to-end` artifact.

`tests/live/canvas-plan.mjs` and `tests/live/canvas-board.mjs` (the installed Board, `PORT` 5884) are the live counterparts with a real harness and model (OpenCode, with the Copilot sign-in when it's there):
the model has to find the canvas tools itself, so it checks the events and the plan, and prints what the agent said.

`tests/live/canvas-preview-act.mjs` (`PORT` 5882) is Preview's actions with a real model, for both kinds of agent: Rosa asks the agent to start
the shop's dev server, open Preview, then read the page, click Pay and take a screenshot with `cowork_canvas_act`, and to tell her an order code
the page only draws on a `<canvas>`. It runs for researcher (Alex's personal agent, on this machine's Chromium), for builder (a team agent in a
gVisor sandbox on the `-browser` image) and for reviewer (a team agent on the plain image, whose actions say to use the `-browser` image). It
checks the code is in the answer (the picture reached the model), that no event holds the picture, and that Rosa and Sam see Preview and the tool
rows. Build both images with this checkout's runner first:
`TAG=cowork-sandbox-opencode:2.4.1-live deploy/sandbox/build.sh` and `TAG=cowork-sandbox-opencode:2.4.1-live-browser deploy/sandbox/build.sh --browser`.

## Add a scenario

A new canvas tool or kind adds:

1. a scenario in `scripted_canvas_agent.py`: a function decorated with `@scenario("<name>")` that gets a `Turn`, and
   uses `turn.write(path, text)`, `turn.tool(name, args)` (returns the tool's text and whether it failed), `turn.say(text)`,
   `turn.prompt` and `turn.memory` (kept between the session's turns, as a model keeps its context);
2. a step in `canvas.mjs` that asks for it in a reply (`… (canvas:<name>)`), waits for the agent's last words, checks
   what Rosa and Sam see, and takes its screenshots with the others.
