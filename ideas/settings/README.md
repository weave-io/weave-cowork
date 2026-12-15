# Settings: one page to set up agents, projects, people and the server

**Status:** built · **Contexts:** Agents, Sandboxing, Projects, Identity, Connections, Hosting (screens only) · **Updated:** 2026-12-15

**In one line:** Settings becomes one page beside the rail, grouped by what you're setting up. New agent is a guided flow
that sets up what it's missing on the way, and every agent's page says what it may do.

The prototype is [`mockups/cowork/settings.html`](../../mockups/cowork/settings.html): twelve steps, from today's dialogs to a
fresh server's first agent, Sam's personal agent and the phone layout. There's free clicking too, Alex or Sam, a fresh
server or one that's set up, and dark or light. Screenshots are in
[`docs/screens/ideas/settings/`](../../docs/screens/ideas/settings/). The planned change, `settings`, is fully applied: its
parts are in the architecture model, and its flow is the view `newAgentGuided`.

## Why

The user, 15 December 2026: a new person has to work out where to click to set up an agent, and what that agent may do.
"Invite an agent" needs a pool, and nothing says what a pool is or where to make one. Settings is "a long list of
incoherent, unchained pages".

These facts are from the code (15 December 2026):

- **The server menu has nine dialogs** (`Sidebar.vue`): Invite an agent, People & agents, Audit, Where agents run,
  Canvas packages, Connections, Services, Server settings, Updates. The rail's gear opens a dialog that only picks a
  theme (`SettingsDialog.vue`). Project settings is a page of its own (`ProjectSettings.vue`).
- **One dialog at a time.** `openModal` replaces whatever is open (`store.ts`). So "Add one in Server settings → Models"
  in Invite an agent throws away the agent you were making. Closing the model provider dialog lands in Server settings
  (`ModelProviderDialog.vue`, `back`).
- **A team agent on a fresh server** takes seven dialogs and pages and three dead ends. You pick "A pool", there's no
  model provider, you add one, start the agent again, find it isn't enabled in any project and that no pool is connected,
  add a pool, then enable it in project settings.
- **What an agent may do is nowhere on the agent.** Edit agent shows its name, instructions, harness, image and model.
  Its repositories, tools, network and budget are in each project's settings. The server already writes an agent's
  boundary in a project as sentences (`Boundary.cs`, `AgentBoundary.vue`), but only Add an agent to a project shows it.
- **Live checks drive these dialogs by test id.** 45 files use the server menu's test ids; `menu-invite-agent` alone
  appears 38 times.

## What it looks like

1. **Settings, one page.** The rail's gear opens it in place of the channel list and the page. Its list is: Get started
   (admins, until it's done), You (profile and appearance), Agents (agents, where agents run, models), Projects (each
   project, new project), People (people, services), Outside services (connections, canvas packages), Server (general,
   updates, audit). "← Lumen Labs" goes back to the channel you were in.
2. **Get started** on a fresh server: set up the server ✓, add your first agent, make a project, invite people, connect
   a git host. Below it is a picture of how a team agent and a personal agent run.
3. **New agent** has these steps: kind, who it is, where it runs, models (team agents only), what it may do, review.
   - **Kind** says what each kind needs and who answers for it.
   - **Where it runs:** with no pool, an inline "Add a pool" shows the command and waits for the pool to connect. For a
     personal agent, it picks a machine of yours or connects one.
   - **Models:** with no model provider, add one inline and check it. A provider that can't serve the chosen harness is
     shown greyed, with the reason.
   - **What it may do:** turn it on per project, and see that project's standing access, network list and budget, and
     who answers its asks. With no project, you can make one here.
   - **A summary beside the steps** fills in as you go, with anything still missing in amber and a link to its step.
   - When it's created: "@reviewer is ready", with a link to its project's channel.
4. **An agent's page** has tabs What it may do (first), Where it runs, Who it is, Activity. What it may do has one
   "Everywhere" card (takes work from, models, network, tool output) and one card per project from its boundary. A
   project it isn't in shows "Enable in docs-site" to that project's lead or an admin.
5. **Where agents run** has pools, their sandboxes' idle and retention settings (moved from Server settings) and
   people's machines, each with what an offline pool means.
6. **Sam (a contributor)** sees You, Agents (team agents in Sam's projects and Sam's own agents), Your machines and the
   projects Sam is in. A team agent's card says only an admin makes one.
7. **Words explain themselves.** Pool, sandbox, harness, model provider, machine, standing access and who answers have
   a dotted underline where they first appear. Click one for a sentence and a link.

## How it fits CoWork

Screens only, plus one read route. Nothing adds a command or an event: the guided New agent sends the commands that
exist today (add a pool, add and check a model provider, create a project, add an agent, enable it in a project).

- **Web:** a new part, Settings (`/settings/*`), replaces the admin dialogs. Project settings moves under it.
- **Agents:** `GET /api/agents/{id}/projects` lists the projects an agent is in, each with its boundary (`Boundary.cs`,
  already in the Agents context), for the agent's page.
- **Sandboxing:** the sandboxes' idle and retention settings show on Where agents run instead of Server settings. Same
  route.

## New words

None. The settled words stay (decision 5).

## Unknowns

**Decided 15 December 2026:** the user took every recommendation below ("I'll go with all of your recommendations").

1. **One page, a big dialog, or keep dialogs?** Options: one page beside the rail; one big dialog with a list (Discord's
   way); keep the dialogs and add only a checklist. **Decided: one page.** It's the only one that gives agents, pools and
   projects pages to link between.
2. **Set up missing pieces inside New agent?** Options: inline, or link out and back with the draft kept. **Decided:
   inline**, with the same commands the standalone pages send.
3. **Where is an agent's access changed?** Options: shown on the agent and changed on the project, or narrower access
   per agent and project (a new rule in Projects, the git proxy and the tool gateway). **Decided: shown on the agent,
   changed on the project.** Per-agent access would be its own idea.
4. **A contributor's personal agent in a project they don't lead.** Options: a request to the lead, or say "ask Rosa".
   **Decided: say "ask Rosa"** for now. A request can come later.
5. **Words.** Options: keep the settled words and explain them, or softer words. **Decided: keep them and explain them.**
6. **Overlap with Mission control.** **Decided:** Settings is how an agent is set up and what it may do. Mission control
   (an idea) is what agents are doing now. An agent's Activity tab points there once it exists.

## What it would take

The slices are in [`docs/build/settings.md`](../../docs/build/settings.md): the Settings page, an agent's page, the guided
New agent, then Get started and the words. The live checks move to two helpers in `tests/live/lib.mjs` (open a
settings section, make an agent) in the first slice that changes what they click.

## Where it came from

The user, 15 December 2026, in a Fleet session ("improve the user experience here a bit").

## History

- 2026-12-15 · prototype · the user asked for a clickable prototype of reimagined settings.
- 2026-12-15 · agreed · the user took every recommendation.
- 2026-12-15 · agreed · slice 1 built: the Settings page and its sections (`/settings/<section>`); the server menu keeps its
  quick actions and Settings.
- 2026-12-15 · agreed · slice 2 built: an agent's page (`/settings/agents/<handle>`) says what it may do, everywhere and project by
  project, from `GET /api/agents/{id}/projects`.
- 2026-12-15 · agreed · slice 3 built: New agent, guided (`/settings/agents/new`), sets up a pool, a model provider and a project
  without leaving it; the old Invite an agent dialog is gone.
- 2026-12-15 · built · slice 4 built: Get started (`/settings/get-started`, admins, until all five are done), the shared `Term` part explaining the
  settled words, and what people who aren't admins see (their projects' team agents and their own, Your machines, no Services). The brief is
  built, in [#183](https://github.com/weave-io/weave-cowork/pull/183), [#190](https://github.com/weave-io/weave-cowork/pull/190),
  [#194](https://github.com/weave-io/weave-cowork/pull/194) and [#197](https://github.com/weave-io/weave-cowork/pull/197).
