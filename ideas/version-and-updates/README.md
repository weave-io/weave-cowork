# Which version runs, and how its updates went

**Status:** built (all of it) · **Contexts:** Hosting, Runners, Sandboxing · **Updated:** 2026-12-14

**In one line:** anyone can see which version of CoWork a server runs, and admins can see whether its updater keeps it
up to date, and why not when it doesn't.

## Why

Nobody can tell from the app whether a CoWork server is up to date: there's no version anywhere, no running commit, no
hint in the interface. An auto-updater already exists for the single-host install (`cowork-host.sh auto-update on`),
but only the server's machine knows what it did. On 13 and 14 December 2026 the demo's updates failed for about a day
(first bzip2 was missing, then a `set -e` bug in the sandbox build script, fixed in #116 and #117), and nothing in
the app showed it.

## What's true today

- **The updater exists** for the single-host install. Every 5 minutes it picks main's newest commit whose required
  checks (".NET build and test", "Web type check, test and build") passed. It backs up the database, builds that
  commit with its own build steps, and restarts the server and the pool. If `/api/setup/status` doesn't answer within a
  minute, it goes back to the previous build and the database backup. It logs to the journal and `$DATA/updates.log`,
  and writes the built commit to `$DATA/app/.cowork-commit`.
- **The server never reads any of that.** There's no version route, and the web app shows nothing.
- **The commit is already in the server's assembly** when it's built from a git checkout: the .NET SDK sets
  `InformationalVersion` to `1.0.0+<full commit>` (seen in a local build). Nothing reads it. The web bundle has no
  version.
- **The container image has no commit.** `deploy/Dockerfile` copies `src/` and `web/`, not `.git`. No image is
  published, and there are no tags or releases.
- **Runners and pools don't say their version** when they connect. The server finds out a runner is old only when a
  call it doesn't know fails ("it's older than this server. Update cowork-runner on its machine."). (Built since: they say it, slice 3.)
- **Bug, handed to its own Fleet session:** a failed update restores the database backup taken before the build, so
  posts written while the build ran are lost, even when the build failed before it touched the server.

## What it could look like

Prototype: [`mockups/cowork/updates.html`](../../mockups/cowork/updates.html). Decisions:
[`mockups/cowork/updates-decisions.html`](../../mockups/cowork/updates-decisions.html).

1. **Rosa** opens the server menu. At its bottom, a quiet line says "CoWork 14 Dec 2026 · 4f2c9e1", with a copy button
   for bug reports.
2. **Alex**, an admin, opens **Updates** from the same menu. It shows what the server runs and since when, which
   updater updates it (the single-host script, following main), whether it's up to date, and its recent updates.
3. When main has moved, Updates says "3 commits behind main · 2 passed their checks · updating within 5 minutes".
   During an update, it shows the step the update is on.
4. When updates fail, every admin sees a bar across the app ("Updates have failed since 13 Dec, 09:10 · still on
   61e3f08 · 14 tries") and a dot on the server menu. Updates shows the step that failed, the last lines of its output,
   that it went back, and the command that shows the whole log on the server's machine.
5. **Where agents run** shows each pool's and machine's runner version. It flags one older than the server, with what
   that stops ("Preview's actions need a newer runner").
6. A server run from a container image shows its version and says "No updater reports to this server".

## How it fits CoWork

- **Updating stays outside the server** (recommended). An **updater** replaces the server's build and reports to it
  through a contract: an update started, it updated, it failed at a step (with its output, and whether it went back),
  and what main has. The server records these as events in Hosting's stream and shows them as views. It never
  replaces itself, and no git host's name goes into it: the updater says what it knows.
- **Event model (for the recommendations):** the updater's report is a command, *Report update*, that produces
  `UpdateStarted`, `ServerUpdated` or `UpdateFailed`. *Report what main has* produces `NewerVersionsSeen`, but only when
  something changed. *Start server* produces `ServerVersionChanged` when the server starts on a version it hasn't run
  before. The views are Updates and Update trouble (the admins' bar and dots). Runner and pool versions ride on the
  connections they already make and show in Where agents run.
- **Tension:** going back after a failed update restores the database, so anything recorded during the attempt
  vanishes. The updater reports the failure after it has gone back, so the report lands in the restored stream.
- **Contracts:** a report route with the updater's own token, which the server keeps in its data folder where only its
  machine user can read it. Runners and pools get an optional version in the connect handshake, so old ones keep
  working.
- **Unchanged:** how the single-host updater picks a commit, backs up and goes back (apart from the bug fix).

## New words

Settled 14 December 2026, in AGENTS.md:

- **Hosting**, a bounded context: what this installation runs.
- **version**: one build of CoWork, named by its commit's date and short id ("14 Dec 2026 · 4f2c9e1").
- **updater**: whatever replaces the server's build with a newer one and reports to it. Today that's the single-host
  script; it's never the server itself.
- **update**: one updater's attempt to move the server from one version to another. It starts, then it updates or
  fails, and when it fails it may go back.
- Never "release channel", because channel is Conversation's word. An updater **follows main**.

## Decisions

The user took every recommendation on 14 December 2026. The planned change was
`docs/architecture/model/proposals/version-and-updates.c4` (applied and removed once built, 14 December 2026), and its board is
`docs/architecture/event-model/version-and-updates.html`. Each decision was set out with options, costs and a
recommendation in
[`updates-decisions.html`](../../mockups/cowork/updates-decisions.html):

1. What a version is: the commit's date and short id (recommended), or numbered releases.
2. Who sees it: everyone, quietly, with update state for admins only (recommended), or admins only.
3. Where updating lives: outside the server, reporting in (recommended), the server updating itself, or showing the
   version only.
4. How admins hear about failing updates: a bar and a dot (recommended), or a dot only.
5. Extra scope: "Update now" and turning updates on or off from the app (recommended: not now).
6. Extra scope: the newer commits' titles when the server is behind (recommended: a count only).
7. Runners and pools: send their version and flag older ones (recommended), not now, or runners that update
   themselves.
8. Container installs: stamp the image only (recommended), or also publish images.
9. The new words above.

## Where it came from

The user, 14 December 2026, after the demo on taron failed to update for a day without anyone seeing it.

## History

- 2026-12-14 · prototype · written down with a prototype and decisions, from the user's question about versions and an
  auto-updater
- 2026-12-14 · agreed · the user took all nine recommendations; the planned change and its board drawn
- 2026-12-14 · built (slice 3) · runners and pools say their version as they connect (X-Cowork-Version, PoolHello.Version), RunnerConnected and
  PoolConnected record it, and Where agents run and a personal agent's activity (for its owner) show it beside the server's: same, older
  (with what that stops and who updates it where), or "doesn't say its version"
- 2026-12-14 · built · slice 2: the single-host updater reports to the server (its own token, POST /api/hosting/updates), and admins see
  Updates, the bar and the dot while updates fail
- 2026-12-14 · built · an update's steps: the single-host script reports each step as its build reaches it (web app, server and runner,
  sandbox image, gVisor, then the switch to the new version), and Updates shows the step, its number out of how many and since when, as the
  prototype's "Updating now" does
- 2026-12-14 · built · a sandbox's runner says its version too (its sandbox image's build): SandboxConnected records it, and Where agents
  run shows it on the sandbox's line beside the server's, saying once per image to update an older one on the pool's machine
