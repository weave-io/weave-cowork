# Build brief: settings

**Status:** built (15 December 2026), in four pull requests: [#183](https://github.com/weave-io/weave-cowork/pull/183) (the Settings page),
[#190](https://github.com/weave-io/weave-cowork/pull/190) (an agent's page), [#194](https://github.com/weave-io/weave-cowork/pull/194) (New agent,
guided) and [#197](https://github.com/weave-io/weave-cowork/pull/197) (Get started, and the words explained).

[ideas/settings](../../ideas/settings/README.md), which the user agreed on 15 December 2026 ("I'll go with all of your
recommendations"). That takes every recommendation in the idea's unknowns, listed below.

- **Prototype:** [mockups/cowork/settings.html](../../mockups/cowork/settings.html). Build what it shows, and nothing
  more. It uses invented data; the real pages show the server's.
- **Planned change:** `settings`, in `docs/architecture/model/proposals/settings.c4` until slice 3 applied the last of it. Slice 1
  applied the Settings part; slice 2 the agent's projects route; slice 3 the flow `newAgentGuided` (now in `views.c4`), and the
  proposal was removed.

**The demo sentence:** on a fresh server, Alex opens Settings from the rail, starts New agent from Get started, adds
a pool, a model provider and the project checkout-app without leaving it, and creates @reviewer. reviewer's page says
what it may do in checkout-app. Sam, a contributor, sees only Sam's own agents, the team agents in Sam's projects and
Sam's machines.

## The decisions (15 December 2026)

1. **Settings is one page beside the rail**, at `/settings/<section>`. Its sections are: Get started (admins, until
   done); You: Profile and appearance; Agents: Agents, Where agents run (Your machines for people who aren't admins),
   Models (admins); Projects: each project, New project (admins); People: People, Services (admins); Outside services:
   Connections, Canvas packages (admins); Server: General, Updates, Audit (admins). The rail's gear opens it, and
   "← <server name>" goes back to the channel you were in. The nine server-menu dialogs become pages. The server menu
   keeps a few quick actions (Invite people, New agent, New project) and Settings.
2. **New agent sets up what's missing inline:** a pool, a model provider, a project. It sends the same commands the
   standalone pages send. The draft is kept across its steps.
3. **An agent's page shows what it may do**, everywhere and project by project, from its boundary (`Boundary.cs`).
   Access is still changed on the project, by its lead. Nothing narrows an agent below its project.
4. **A contributor's personal agent in a project they don't lead:** the screen says "<lead> adds agents here". No new
   request.
5. **Keep the settled words** and explain them where they first appear (a dotted underline; a click shows a sentence
   and a link).
6. **Settings, not Mission control:** Settings is how an agent is set up and what it may do. Mission control isn't
   built; an agent's Activity tab shows what `AgentActivity.vue` shows today.

## Pull requests, in order

Each is one logical piece, with its tests, CI green, a live check and screenshots of the real app (dark and light,
desktop and phone), as AGENTS.md says. Screenshots go in `docs/screens/settings/`.

1. **The Settings page and its sections.** Alex opens Settings from the rail and finds pools under Agents → Where
   agents run.
   - The `/settings/:section` route in the shell, its section list (`components/settings/`), the phone layout (the list,
     then a page with a back button).
   - Each dialog's content becomes a page: Profile and appearance (`SettingsDialog.vue` plus who you are), Agents (the
     agent half of `People.vue`, with Edit and Activity as today), Where agents run (`WhereAgentsRun.vue`, plus the
     sandboxes' idle and retention fields from `ServerSettings.vue`), Models (`ModelProviderList.vue`), People, Services,
     Connections, Canvas packages, General, Updates, Audit. A project's settings (`/p/:id`) shows inside Settings under
     Projects. Move the insides as they are: this slice changes where things are, not what they do.
   - The server menu shrinks to its quick actions and Settings. The pool bar, the update bar and the dots point at the
     pages. Connect a service's return (`?connected=`) lands on Connections.
   - Keep the test ids of controls that stay (`add-pool`, `pool-code`, `save-idle`, `settings-models`, …). Add
     `openSettings(page, section)` to `tests/live/lib.mjs` and `tests/e2e/scratch.mjs`, and move every check that
     clicked `menu-<x>` to it. Run the live checks it touches.
   - Apply the `settingsScreens` part to `cowork.c4` (it replaces `adminScreens`; update `projectScreens` and
     `connectionsScreen`), and `docs/design-system.md` for the section list.
2. **An agent's page.** Alex opens @reviewer from Agents and reads what it may do in checkout-app.
   - `GET /api/agents/{id}/projects`: the projects it's enabled in, each with its boundary, for whoever may see the
     agent (admins, its owner, people in those projects). Server tests for who sees what.
   - `/settings/agents/:handle` with tabs What it may do (an Everywhere card, then a card per project from
     `AgentBoundary`), Where it runs, Who it is (Edit agent's form), Activity. "Enable in <project>" for that project's
     lead or an admin, through the existing `PUT /api/projects/{id}/agents/{agentId}`.
   - Apply `agentProjects` to `contexts/agents.c4`.
3. **New agent, guided.** On a fresh server Alex creates @reviewer without leaving New agent.
   - `/settings/agents/new` replaces `InviteAgent.vue` (so "new" is refused as a new agent's handle; an agent already called @new keeps it, and
     its page is `/settings/agents/@new`): kind, who it is, where it runs, models (team agents),
     what it may do, review, and the summary beside it. Inline Add a pool (the command, then waiting for it to connect),
     Connect a machine, Add a model provider (check, then add), New project.
   - A personal agent's machine: pick one of yours that's connected, or connect another; the enrol code and the
     command work as today.
   - Add `newAgent(page, { kind, … })` to `tests/live/lib.mjs`, and move the 38 checks that went through
     `menu-invite-agent` to it. Run the live checks for both kinds with a real harness.
4. **Get started, and the words explained.** A fresh server opens Settings on Get started; Sam sees only what Sam can
   use.
   - Get started's five items, from what the server knows (people besides you or an invite made, a project, an agent, a
     git host connection), and the picture of how agents run. It leaves the list once all five are done.
   - A shared `Term` part in `web/src/components/ui/` with the explanations, used on the pages the prototype shows.
   - What people who aren't admins see in each section.

## Not in this brief

Narrowing an agent's access below its project's (decision 3), a request to a lead to enable someone's personal agent
(decision 4), pool kinds other than podman in Add a pool, and Mission control.
