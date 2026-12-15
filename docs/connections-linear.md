# Connecting Linear, and the check against the real Linear

CoWork connects to Linear as the company, through an OAuth application the company makes once and installs in its
workspace, where it acts as itself (Linear's `actor=app`), never as the person who connected it (Connections, decided
13 December 2026). In Linear, CoWork is the author of what agents write; CoWork records who asked, and the tool gateway
adds a line saying so to each comment and new issue. Agents reach Linear's hosted MCP server through CoWork's tool
gateway, which checks each call against the task's access for the team it touches and adds a short-lived token on the
way out; a sandbox never holds one. The application's client secret, and the refresh token Linear hands back when it is
installed, stay on the server, encrypted under the server's key ring.

The live checks run against a stand-in for Linear on the dev machine (`tests/live/linear-standin.mjs`). This page is
for the check against the real Linear, with a throwaway workspace and application made for it. It needs a person with a
Linear account; nothing here is done by an agent.

## 1. A throwaway workspace

1. In Linear, open the workspace menu → **Create or join a workspace**, and make a new one with an invented name that
   is clearly a test, for example `Lumen Labs CoWork test`. The free plan is enough.
2. Make a team named **Checkout** with the key **LUM**, and a second team, **Payments**, with the key **PAY**.
3. In Checkout, make an issue titled `Refunds round the whole order instead of each line`. Note its identifier
   (`LUM-1` in a new team; the check takes it as `LINEAR_ISSUE`). In Payments, make any issue and note its identifier
   too (`LINEAR_OTHER_ISSUE`).

## 2. The OAuth application

In the workspace: **Settings → API → OAuth applications → Create new** (linear.app/settings/api/applications/new).

| Field | What to put |
|-------|-------------|
| Application name | `CoWork Lumen test`: it is the name Linear shows as the author of what agents write |
| Developer name and URL | anything; your CoWork server's address will do |
| Callback URLs | `<your CoWork address>/api/connections/callback`, for example `http://127.0.0.1:5884/api/connections/callback`. CoWork's Connections dialog shows this address too. A local address works: Linear sends the browser there, not a request of its own. |
| Public | leave off: only this workspace installs it |
| Client credentials | leave off: CoWork installs the application with the authorize page, so it gets a refresh token |
| Webhooks | leave off: CoWork doesn't use them |

Press **Create**. On the application's page, note the **Client ID** and the **Client secret**. Keep the secret
somewhere only you can read, and rotate it once the check is done.

CoWork asks Linear for the scopes `read,write` and for `actor=app`. What an agent may do with them in a task is decided
by CoWork, team by team: reading the project's own teams without asking, writing only when a lead lets agents write or
someone allows it, and nothing in a team the task wasn't given or allowed.

## 3. Where the application's details go

Nowhere in configuration: an admin enters them in CoWork, once.

1. Start CoWork without `COWORK_CONNECTIONPACKAGES__LINEAR__ORIGIN`. Linear's addresses are in the Linear connection
   package that ships with CoWork (`src/CoWork.Server/Connections/Packages/linear/connection.json`: `https://linear.app`,
   `https://api.linear.app` and `https://mcp.linear.app/mcp`); that setting moves them all to the stand-in, for checks.
2. Sign in as the admin, open the server menu → **Connections → Connect a service → Linear**.
3. Enter the **Client ID** and the **Client secret**, and press **Save and install on Linear**.
4. On Linear's page, check it says the application will act as itself, choose the test workspace, and press
   **Authorize**. Linear sends you back to CoWork, which says **Linear is connected** and how many teams it reaches.

The client secret and the refresh token are encrypted in the server's secrets (like the model provider's key) and are
never in an event or a sandbox. Linear replaces the refresh token each time CoWork uses it, and CoWork keeps the new
one. If the key ring is lost, connect Linear again.

## 4. Running the real check

The end-to-end check of outside tools, `tests/live/tools-on-demand.mjs`, runs against the stand-in by default. Against
the real Linear it sets the application up from these variables, connects Linear as the admin (one of the two routes
below), then gives Checkout app your Checkout team, and builder reads and comments on your issue.

- `LINEAR_ISSUE` is the issue in Checkout (`LUM-1`), `LINEAR_OTHER_ISSUE` the one in Payments (`PAY-1`).
- The check needs what every live check needs (AGENTS.md, the dev machine): Dex for sign-in, rootless podman with
  gVisor, a sandbox image with this checkout's runner (`TAG=cowork-sandbox-opencode:aod CTX=$HOME/.cache/cowork-aod-sandbox-build
  deploy/sandbox/build.sh`, then `COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:aod`), and the GitHub Copilot sign-in
  for the model.

### A machine with a display: a window

With `HEADED=1` the check opens Linear's authorize page in a browser window you can use: sign in to Linear there and
press **Authorize**; the check waits five minutes for it.

```sh
LINEAR=real HEADED=1 \
LINEAR_CLIENT_ID=… LINEAR_CLIENT_SECRET=… \
LINEAR_ISSUE=LUM-1 LINEAR_OTHER_ISSUE=PAY-1 \
COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:aod \
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/tools-on-demand.mjs
```

### A headless machine: the paste route

Without `HEADED`, nobody can see the check's browser, so it asks you to authorize in your own browser and paste back
where Linear sent you (`tests/live/connect-by-paste.mjs`; a Google package will use the same route):

1. The check prints Linear's authorize address (it holds only the application's client id and CoWork's state) and the
   file to paste into: `CALLBACK_FILE`, or `$TMPDIR/cowork-callback-<port>.url` (`/tmp/cowork-callback-5884.url` when
   `TMPDIR` isn't set).
2. Open that address in your own browser, on any computer, sign in to Linear and press **Authorize**.
3. Linear sends your browser to `http://127.0.0.1:5884/api/connections/callback?code=…&state=…`, which it can't load
   (CoWork runs on the other machine). That's expected: copy the whole address from the address bar.
4. On the machine running the check, put it in the file, on one line, for example `cat > /tmp/cowork-callback-5884.url`,
   paste, Enter, Ctrl-D.

The check waits 15 minutes for the file, opens the address in the admin's own browser context (the callback needs the
admin's sign-in and the state CoWork made, and Linear's code is used once, by CoWork), deletes the file and carries on.
It never prints the address you pasted: it holds the code.

```sh
LINEAR=real \
LINEAR_CLIENT_ID=… LINEAR_CLIENT_SECRET=… \
LINEAR_ISSUE=LUM-1 LINEAR_OTHER_ISSUE=PAY-1 \
COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:aod \
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/tools-on-demand.mjs
```

The paste route is checked against the stand-in with `PASTE=1`, and `tests/live/paste-callback-standin.mjs` playing
the person: it reads the authorize address from the check's log, follows the stand-in's Install link and writes the
callback into the file.

The server listens on port 5884 unless `PORT` says otherwise; the callback URL in step 2 must match it. Afterwards,
look at the issue in Linear: the comment is by the application (`CoWork Lumen test`), and ends with
"Asked by Rosa in #checkout-app · done by builder". In CoWork, the thread's row says "Commented on LUM-1 in Linear ·
as CoWork · asked by Rosa", and nothing about the Payments issue reached Linear, because Rosa denied it.

## 5. What the real check proves that the stand-in can't

The stand-in is built from Linear's documentation, so these are the things only the real Linear can confirm:

- the authorize page with `actor=app` and the token endpoint's `authorization_code` and `refresh_token` grants;
- that Linear's hosted MCP server (`https://mcp.linear.app/mcp`) accepts the application's OAuth token as
  `Authorization: Bearer`, as its documentation says;
- the names and arguments of Linear's MCP tools that CoWork's Linear package reads, whether they carry `readOnlyHint`,
  and the shape of their results. Reads were checked on 14 and 15 December 2026 with a personal API key on
  `mcp.linear.app`: `get_workspace` answers `{ id, name, url }`, `list_teams` `{ teams: [{ id, key, name, … }] }`,
  `list_issues` `{ issues: [...] }`, and an issue's identifier (`LUM-1`) is its `id`, its internal id `uuid`, its team
  `team` (the team's name) and `teamId`; comments are made with `save_comment`; every tool carries `readOnlyHint`. The
  stand-in and the tests' pretend Linear answer in those shapes. Writes weren't tried against the real Linear;
- that a comment made through the application shows CoWork's application as its author, with the line saying who asked.

## 6. Cleaning up

Delete the comments the check made, revoke the application's authorization in the workspace (**Settings →
Applications**), delete the application (which revokes its tokens), and, when you no longer need it, the workspace.
