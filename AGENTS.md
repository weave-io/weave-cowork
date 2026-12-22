# Weave CoWork: agent instructions

Weave CoWork is a self-hosted Discord for people and agents: text and voice channels, people who sign in, agents with
their own identities on any harness, and threads that are harness sessions. The architecture as built is the model in
`docs/architecture/model/` (its README says how to look at it): start every design conversation from it. The screens
are in `mockups/cowork/` (`index.html` is the click-through). Read both before changing behaviour.

## Toolchain

- **.NET 10** for the server, the runner and their tests (`dotnet build`, `dotnet test`). Solution: `CoWork.slnx`.
- **bun** for the web app in `web/`: `bun install`, `bun run <script>`, `bunx <tool>`. Never `npm` or `npx`.
  bun lives in `~/.bun/bin` on the dev machine: `PATH=$HOME/.bun/bin:$PATH`.
- SQLite through `Microsoft.Data.Sqlite` + Dapper, with numbered SQL migrations.

## Layout

```
src/CoWork.Server     ASP.NET Core: minimal APIs, SignalR hubs, auth, SQLite, serves the built web app
src/CoWork.Runner     cowork-runner: connects out to a server, runs agents' harness sessions over ACP
src/CoWork.Contracts  what the server and the runner say to each other
web/                  Vue 3 + Vite + TypeScript + Tailwind; built into the server's wwwroot
tests/                xUnit projects; web tests with vitest
deploy/               Dockerfile, docker-compose.yml, examples
docs/                 build briefs, screenshots
docs/architecture/model/  the architecture model (LikeC4): contexts, parts, contracts, where it runs, flows, proposals
ideas/                ideas not yet decided, one folder each (ideas/README.md)
mockups/cowork/       prototypes and plan pages
```

## The model (don't blur these)

- **Member:** a person or an agent. Both have a handle and a display name; posts have an author member.
- **Person:** signs in with single sign-on (the server's OpenID Connect provider; no passwords) and joins with an invite
  link. The first person to open a fresh server sets it up and is admin.
- **Agent:** has **instructions** and a **harness command**, and is one of two kinds. A **personal agent** has an
  **owner** (a person) and runs on the owner's **machine**, where a **runner** enrols with a one-time code and then
  authenticates with a token the server stores only as a hash. A **team agent** is made by an admin and enabled per
  project; each of its threads gets a **sandbox** on a **pool**, and it uses the server's models through the gateway.
- **Channel:** text or voice, in a project or server-wide. Members see a channel only if they may.
- **Thread:** hangs off a post in a channel. **A thread that involves an agent is backed by one harness session per
  agent**, run by that agent's runner in the thread's **workspace**. A reply is a prompt to that session only if it
  **mentions the agent** (every follow-up does, even an answer to the agent's own question), wrapped with its author and
  how much is new in the thread; people talk to each other there too. A direct message with one agent needs no mention.
- **Who answers approves:** an agent's permission requests go only to whoever answers for it (a personal agent's
  owner; for a team agent, whoever started the thread, then a project lead); everyone else sees that it's waiting.

## Rules for building for agents (learnt in Weave Fleet)

1. **Harness specifics stop at the runner's adapter.** The server never knows which harness answers. ACP (Agent
   Client Protocol, JSON-RPC over stdio) is the first adapter; any harness that speaks ACP works (`opencode acp`, Zed's
   Claude Code adapter, `copilot --acp`). Expect gaps and add native adapters only when ACP can't do something.
2. **One piece of work, one session.** A thread is a session: small contexts, threads run side by side.
3. **Agents pull context; we don't inject it.** No channel history pasted into prompts. Agents get tools
   (`cowork_read_channel`, …) and use them when they need to.
4. **Say who's speaking.** A message reaches a session as
   `<cowork-message from="@rosa" name="Rosa" owner="false" channel="#general" thread="…">text</cowork-message>`.
5. **Asks go to whoever answers for the agent**, as cards with buttons; others see "waiting for Alex".
6. **Limit loops.** Agent-to-agent turns in a thread stop after 3 without a person.
7. **Harness updates break things.** Pin the harness version in tests; live-check with a real harness.
8. **Processes:** start harnesses in their own process group and kill by your own PID or group. Never kill by name
   (`pkill -f opencode`, `pkill node`): the dev machine runs other agents and a live Weave Fleet.

## Before building anything: a prototype and the unknowns

No functionality is built until the user has seen it and decided.

Ideas start in `ideas/`, one folder each, and are fleshed out there (`ideas/README.md` says how an idea moves). When
the user wants one built, it goes through the steps below. Only the user agrees to, parks or drops an idea.

1. **A clickable mockup and prototype** in `mockups/cowork/`, in the app's own look, that walks through the change as a
   person would use it. Show it beside the chat (a page tab) and check it yourself first (Playwright, desktop and phone,
   dark and light). A change to the architecture is also drawn as a planned change in the architecture model (below),
   with its main flows, and talked through on the model's views.
2. **Every unknown put to the user** with the options, what each costs and a recommendation: open design choices,
   vocabulary, what changes for existing data, harness or provider limits nobody has tested yet. Find the facts in
   the code and by trying things; leave only the decisions.
3. **Build once the user has said yes**, and only what they agreed to. A new question during the build goes back to
   them; anything extra is asked about, not added.

Bug fixes and refactors that change nothing anyone sees don't need a prototype. They still go through a PR (below).

## Who decides what

The user decides CoWork's functional and architectural direction: what gets built, how it should work for people, and
the architecture's big choices (they answer the prototypes and the unknowns above). Everything after that is the
agents' job, without the user: building, checking, opening, watching and merging PRs, and finding and fixing bugs. Don't
ask the user to review a PR, approve a merge or say "go on" once a direction is decided; ask only when a genuinely new
functional or architectural question comes up.

## Pull requests

- **Agents drive every PR from start to merge.** An agent opens it, watches it (`gh pr checks --watch --interval 60`),
  fixes what fails or conflicts, and **merges it as soon as it's green** with the checks below. Then the next piece of
  work starts. Nobody waits for a person's review.
- **One PR, one logical piece of functionality**: a brief's slice, a fix, a refactor. Not a pile of unrelated changes,
  and not half a feature. A refactor that a feature needs goes in its own PR first.
- **No PR without screenshots** of the real app showing what changed (dark and light where it matters), in the PR
  description and under `docs/screens/<brief>/`. Look at them before posting. A change with nothing to see (a
  refactor, CI, docs) says so and shows the checks instead.
- **Green means:** the PR's CI checks pass (build, `dotnet test`, `bun run test`, the type check, the web build) and the
  live checks for what it touches were run, with the result in the description. Don't open a PR to find out whether CI
  passes: run the checks first.
- **Small commits inside the PR**, each with its tests. Commit messages say what and why. Work on a branch; `main`
  only moves by merged PRs.
- **The description says** what it does, why, how it was checked, and what's not done.

## Bugs

Every bug, whoever finds or reports it, goes through the same triage, in **its own Fleet session** (start one with
`fleet_session_start` or Fleet's API; don't fix it inside the work where you found it):

1. **Reproduce it** before changing anything: the steps, the input, what happens and what should happen.
2. **Find the root cause** in the code, with evidence (a test, a log, a trace), not a guess.
3. **Write a test that fails** for that reason. No fix lands without one.
4. **Fix it**, with enough tests around it that it can't come back unnoticed.
5. **Open a PR, watch it, merge it when it's green**, as for any PR. The description says the cause, the failing test and
   the fix.

## Domain language and boundaries (domain-driven design)

CoWork is split into bounded contexts. Each has its own words, and a word means one thing inside its context. Use
these words in code, tests, screens and docs; when a new idea needs a word, agree it with the user and add it here
before using it.

| Context | What it owns | Its words |
|---------|--------------|-----------|
| **Identity** | who someone is and what they may join | person, sign-in (OIDC issuer + subject), sign-in provider, invite, admin, service |
| **Conversation** | what people and agents say | member (a person or an agent, nothing else), channel, post, thread, reply, archived, side conversation, draft reply, mention, client id (the id a browser gives a message before sending it: the same client id from the same author is the same post), private line (what only the person who mentioned an agent sees under their post when the agent didn't take it), request (something only a person can do, in their inbox with one button, that would let an agent take work it couldn't; never "ask") |
| **Agents** | who an agent is and who answers for it | agent, team agent, personal agent, owner (a personal agent's), who answers, instructions, harness command, agent folder, ask, task, memory (told, learned) |
| **Projects** | the work an agent may touch | project, lead, contributor, repository, folder, branch, network list, budget |
| **Sandboxing** | where a thread's harness runs | pool (its kind: podman, Kubernetes, …; online or offline), pool protocol, sandbox (offline, lost), sandbox template, thread token, egress proxy, start afresh |
| **Connections** | what CoWork may act on outside, for whom, and for how long | connection, connection kind, connection package, connection service, connection protocol, resource, account-wide, access, standing access, credential broker, git proxy, tool gateway |
| **Runners** | running harness sessions | runner (the process, on a machine or in a sandbox), machine, harness session, workspace (a thread's), adapter (ACP) |
| **Artifacts** | what agents show | artifact, version, page, canvas, canvas kind, canvas package, viewer, canvas service, action, document, source, shared state, presence, follow, suggestion, whiteboard, section, sticky, arrow |
| **Library** | what a project knows, filed once | library, librarian (a role), catalogue, card, fact, replaces, topic, filing queue, filing round |
| **Voice** | talking live | voice channel, call, room |
| **Automations** | work that starts without a mention | automation, trigger, step, run, approval, schedule, incoming webhook, outgoing webhook, form |
| **Hosting** | what this installation runs | version, updater, update, follows main |

- **Contexts talk through their own contracts** (events, `CoWork.Contracts`), not by reaching into each other's tables
  or classes. A word from one context crossing into another is translated at the boundary.
- **Words settled with the user** (3 December 2026, `mockups/cowork/vocabulary.html`). Use these in anything new;
  older code, screens and docs are renamed to them context by context:
  - **runner** is the process that runs harness sessions, on a person's machine or inside a sandbox. A pool is never a
    runner. Where a personal agent's runner runs is a **machine** (`host` in code).
  - **workspace** is where a thread works: one per thread and agent (a worktree, a folder, an empty folder, or a
    sandbox's volume). A project has **repositories** and **folders** ("project folders" in code); an agent's own
    folder is its **agent folder**.
  - **team agent** and **personal agent**, never "team template": both are agents. "Template" only means a
    **sandbox template**, what a sandbox starts from.
  - **pool** is any sandbox back end, whatever its **kind** (podman, Kubernetes, AWS Fargate, your own), and it speaks
    the **pool protocol**. "Provider" only means the **sign-in provider** or the **model provider**, always qualified.
  - A pool is **online** or **offline**: offline once it has been gone longer than the grace period (30 s). A sandbox on an
    offline pool is **offline** (its workspace is still there; the thread shows "waiting for pool-01"); one whose pool was
    removed is **lost** ("can't come back"), and **Start afresh** makes a new one elsewhere (settled 3 December 2026,
    `mockups/cowork/pool-offline-decisions.html`).
  - **member** only means a person or an agent. Server roles: admin or none. Project roles: **lead** and
    **contributor**. An agent takes work from "anyone in the project" or only its owner.
  - No **category**: a project groups channels. Say **harness session**, not "session"; the cookie is a **sign-in**.
    Say "a harness that speaks ACP", not "ACP agent".
  - **Canvas words** (settled 12 December 2026, `mockups/cowork/canvas-plan.html`): a **canvas** is something shown
    beside a thread, of one **canvas kind**, with state and versions, shared by everyone who sees the thread. A
    **canvas package** is an installable folder of kind declarations and their files (an admin installs it, a lead
    enables it per project). A **viewer** is how one file type shows in an artifact canvas. A **canvas service** is a
    package's own process, which connects out like a pool; never "canvas provider". An **action** is a named,
    schema-checked thing a built-in or service kind does; one declared with `asks` becomes an ask.
  - **task** (settled 13 December 2026, `docs/architecture/event-model/mention-becomes-a-task.html`): one agent's work in
    one thread, from the mention that gives it until the thread is resolved, followed by a state machine in Agents
    (offered, accepted, refused, working, waiting on an ask, done). Not a harness session (the running side, Runners)
    and not a thread (Conversation's). A refused mention is a task that never started. The verbs stay "give work" and
    "takes work from".
  - **Connections words** (settled 13 December 2026, `docs/architecture/event-model/access-on-demand.html`): a
    **connection** is the company's account in an outside service, added once by an admin and connected as the company
    (an app install or a company token), never through one person's login; agents act through it as CoWork. It is of
    one **connection kind** (a git host kind, GitHub first; one MCP kind for Linear, Notion, HubSpot). A **resource** is
    one thing a connection reaches: a repository, a Linear team, a Notion teamspace; for tools, each connection kind
    knows how calls name their resource (decided 14 December 2026: tool scope is per team, per tool kind; for Linear,
    team ids, team keys, and issue identifiers like LUM-142, which carry the team key). A project has no accounts of its
    own: a lead picks which resources it gets, its **standing access**, which its agents use without asking. **Access**
    is one task's permission to use one resource, read or write, through one connection, until the task ends. The
    **credential broker** hands out short-lived credentials, never the secret; the **git proxy** and the **tool
    gateway** check a task's access and add them on the way out. A sandbox never holds a repository or tool credential.
    In outside tools CoWork is the author; CoWork records who asked, and commits and comments name them. People's own
    accounts are not in the first version (decided 13 December 2026).
  - **Connection package words** (settled 14 December 2026, `mockups/cowork/connection-packages-decisions.html`): a
    **connection package** is an installable folder (`connection.json`) that declares one connection kind: how CoWork
    connects to the service as the company, what its resources are, how a call names one, which calls write and where
    who asked goes. Some ship with CoWork (Linear); an admin installs others. A **connection service** is a package's
    own process, for a service with no hosted MCP server; it connects out like a pool and keeps its own credential.
    Never "connector" or "provider". It speaks the **connection protocol**. **account-wide** is the resource that
    stands for everything in a connection's account that names no other resource (Linear's projects and documents,
    Google files outside shared drives); never "workspace", which is a thread's.
  - **Writing-together words** (settled 14 December 2026, `mockups/cowork/writing-together-plan.html`): a **document** is a
    canvas kind that people and agents write in at the same time, one per **source** (where it lives and is saved back
    to: CoWork, an artifact, a repository file, an issue). **Shared state** is a canvas kind's state that merges
    everyone's edits (a CRDT) instead of refusing a stale change. **Presence** is who has a canvas open and where they are
    in it; it is never stored. To **follow** someone is to have your view go where theirs goes, across the thread's
    canvases, until you move. A **suggestion** is a change someone proposes, which a person accepts or rejects.
  - **Everyday conversation words** (settled 15 December 2026, `mockups/cowork/everyday-conversation.html`): a **reaction**
    is an emoji a member adds to a post; a **signal** (Agents) is a reaction an agent acts on: 👀 it took the work, ✅
    resolve, 🛑 stop its turn. A **direct message** is a conversation between two members and a **group message** one
    between several; neither is a channel to people, though both are stored as a channel of kind `direct`. **Edit
    history** is every version of a post. A **pin** marks a post in its channel. **Later** is one person's saved messages,
    **reminders** (a time to bring a post back to one person, set by them or by an agent they gave work to; never a
    request) and **scheduled messages**. **Activity** is the one list that replaces Mentions. A **forum channel** is a
    channel of posts, each with at least one **tag**. A **status** (Identity) is what a person says about themselves; for
    an agent, CoWork shows what it knows.
  - **Automations words** (settled 15 December 2026, `mockups/cowork/automations.html`, `ideas/automations/`): an
    **automation** is the event model's automation, made on screen by a lead: its **trigger** (a post, a reaction, a
    form, a **schedule**, an **incoming webhook**, a service's post) and conditions fill its to-do, and its **steps** are
    the commands it sends (give work, post, ask for **approval**, call an **outgoing webhook**). A **run** is one item
    of that to-do worked through, in a stream of its own; a repeat with the same grouping key joins the open run. An
    automation runs for one named person, who answers its agents' asks and its approvals (by default whoever made it;
    the project's leads when they're away or leave). Leads make and turn on automations; agents and contributors may
    draft them. An agent's words post as the agent "via" the automation; fixed text posts as the automation, which is
    not a member. A **form** is a set of questions in a channel; filling it in posts as you. Webhooks are always
    "incoming" or "outgoing".
  - **archived** (Conversation, settled 16 December 2026, `mockups/cowork/thread-lifecycle.html`): a thread's end. An
    archived thread has left its channel's list, its agents have left it and its sandbox and harness sessions are freed,
    but its whole history stays: in search (marked archived), read only from the channel's Archived list, and readable by
    agents. Nobody posts in it ("Continue in a new thread" links back), so it can later move to cold storage. Never
    "closed" or "deleted". **Done** (resolved) still means finished but reopenable.
  - **Whiteboard words** (Artifacts, settled 17 December 2026, `mockups/cowork/whiteboard.html`, `ideas/whiteboard/`): a
    **whiteboard** is a built-in canvas kind people and agents draw on together, an endless board with everyone's cursor
    and follow. A **section** is a named area of a whiteboard that holds what's in it; never "frame", which a frame kind
    means. A **sticky** is a sticky note on a whiteboard; never "note" (a canvas note's, and memory's). An **arrow** is a
    line between two parts of a whiteboard that follows them; never "connector", which Connections bans. "Board" alone is
    the Board example package's (cards in columns).
  - **side conversation** (Conversation, settled 16 December 2026, `mockups/cowork/side-conversations.html`): a direct
    message with an agent about one thread, started with **Talk privately** on a post or the thread, and shown beside
    that thread only to the person who started it (and under their direct messages). It is its own harness session; the
    agent may read the thread it's about because that person can. Never "ask privately": an ask is an agent's permission
    request. A **draft reply** is text an agent writes for a person's reply box in a thread; it posts only when that
    person sends it, as them, with no mark.
  - **service** (Identity, settled 15 December 2026): a caller that is neither a person nor an agent, such as
    checkout-app CI, known by an OIDC issuer and the claims to match; it may post in channels an admin names and
    nothing else, and isn't a member. Always "a service such as …", never bare: a **canvas service** is Artifacts'.
  - **Hosting words** (settled 14 December 2026, `mockups/cowork/updates-decisions.html`): a **version** is one build of
    CoWork, named by its commit's date and short id ("14 Dec 2026 · 4f2c9e1"); no numbered releases. An **updater** is
    whatever replaces the server's build with a newer one and reports to the server what it did (the single-host script
    today); the server never updates itself. An **update** is one updater's attempt to move the server from one version to
    another: started, then updated or failed, and when it failed, whether it went back. An updater **follows main**;
    never "release channel" (channel is Conversation's word). A runner's and a pool's versions stay with Runners and
    Sandboxing.
  - **Library words** (settled 16 December 2026, `mockups/cowork/library-catalogue.html`, `ideas/library-catalogue/`):
    **Library** is a bounded context of its own. A project's **library** is what it knows, filed once. The **librarian**
    is a role: whoever holds it keeps the library (files, confirms, keeps topics, settles facts) and answers from it.
    One team agent per project holds it: CoWork's built-in team agent `@librarian`, unless a lead gives it to another.
    The **catalogue** is the library's cards, facts and topics, kept by the server as events in `library-{project}` and
    the views built from them, with no model in it; never "memory", and never bare "index" (search's). A **card** is
    what's filed about one finished source (a resolved thread, a named document version, an artifact version): its
    topics, its facts and the posts they came from. An agent drafts its own thread's card as it resolves; the librarian
    confirms it. A **fact** is one dated statement on a card, which a later fact can **replace**; never "claim"
    (Identity's). A **topic** groups cards across channels. A **filing round** is one harness session in which the
    librarian files what waits in the **filing queue**. A card is seen only by people who see every one of its sources.
  - **Memory words** (settled 16 December 2026, `mockups/cowork/memory.html`, `ideas/memory/`): **memory** (Agents) is what
    agents carry from one thread to the next: a layer's list ("Checkout app's memory") and one item in it ("fixer
    remembered…", "3 memories"); never "note", which is a canvas note's. Each memory belongs to one layer: Lumen Labs (the
    server), a project, a private channel or group message, an agent, or a person. It was **told** (by a person) or
    **learned** (by an agent). A thread **off the record** saves no memories. Privacy is the cornerstone: a person's memory
    is seen only by them (admins included), a memory is loaded only into a harness session that only people who may see it
    can talk to, and forgetting deletes its text.
- **Stored names stay.** Event types and their values (`RunnerEnrolled`, `PoolCreated`, `placement: "pool"`, a role
  of `"member"`) are never rewritten: map them to the settled word where they're read. Anything deployed runners and
  pools send (hub addresses, enrol routes, JSON fields, the CLI) keeps its old name as an alias for at least a release.
- Name things by the domain, not by when they were built: no `RoundTwoTests`, `Brief7`, `phase10` in new names.

## The architecture model

`docs/architecture/model/` is CoWork's architecture in one model (LikeC4), organised by the bounded contexts above. It
is the reference for every design conversation: you drill from the context map into a context, then into its parts,
and each part names the code it comes from. Its README says how to look at it and how to change it.

- **It describes what is built.** A pull request that changes the architecture (a part, a route or hub method, a
  contract, a part moving between contexts) changes the model in the same pull request, and `likec4 validate` runs in
  CI.
- **Designs start as planned changes:** a `diff` in `docs/architecture/model/proposals/`, which changes nothing until
  it is applied. Talk it through on the views it changes, with its flows. Apply it in the pull request that builds it.
- **Contracts are marked** (`-[contract]->`, with the route, hub method or record), so each side can change on its own
  while its contract holds.
- **Shortcuts are recorded** in `crossings.c4`: where a context reads or writes another's tables or calls its classes
  instead of a contract. Fixing one, or agreeing to keep it, removes its line.
- **Pinpointed questions get a view:** "show me CoWork tools" means opening that view (`build-page.sh` makes a page
  for a page tab), not describing it in prose.

## Designing with an event model

CoWork is event-sourced, and every design is talked about and drawn as an event model (settled with the user,
13 December 2026). It has four kinds of thing, and nothing else:

- **Command:** what someone or something asks for. A decision checks it against the current state and produces events,
  or refuses. Only a command produces events.
- **Event:** a fact, named in the past tense, in the stream of the one thing it's about (`thread-42`, `channel-3`).
- **View:** a projection of events. Screens read views. A view never produces an event.
- **Automation:** reads a view (its to-do list) and produces commands. A rule of the form "whenever …, then …" is an
  automation. What an outside system says (a runner, GitHub, an email) comes in as a command in CoWork's words.

So every arrow in a design is one of four: a screen sends a command, which produces events; events build a view that a
screen reads; events build a view that an automation works through, producing commands; an outside system's message
becomes a command. Ask of any design which command made each event, which view each automation reads, and which events
build that view.

- **Running things inline is an optimisation, not part of the model.** A command may produce several events, and an
  automation may run in the same transaction as the event it reacts to (and then so must the projection its view
  reads). Choose it per automation when a latency budget needs it: your own post on screen within 100 ms, an agent
  visibly working within 1 s. It never changes how a design is described or drawn.
- **Notifications are views.** Telling someone something is a view they read, with any fix as an ordinary command. Only
  telling someone outside CoWork (an email, a push) is worth recording as an event.
- **Mark tensions.** A **tension** (settled 13 December 2026; event storming calls it a hot spot) is a place where
  two things pull against each other: a rule decided in a context it doesn't belong to, an event that is really a work
  item, a fact in the wrong stream. CoWork as built has some, for example `Dispatcher.Post` deciding the thread, who
  joins and the prompt inside the post's own decision. Draw what's built as it is, and mark each tension.
- **Boards live in `docs/architecture/event-model/`**, one page per flow, next to its planned change in the
  architecture model.

## Extension points

CoWork's parts that vary from one installation to the next sit behind a contract, so supporting another one needs no
change to CoWork itself:

- **Sandbox provisioning:** the server speaks the pool protocol (`src/CoWork.Contracts/Protocol.cs`) and never knows
  whether podman, Docker, Kubernetes or ECS Fargate made the sandbox. A new kind of pool is a separate process that
  implements the protocol and passes its checks.
- **Harnesses:** behind the runner's adapter (rule 1 above).
- **Sign-in:** any standard OIDC provider, nothing vendor-specific.
- **Models:** through the model gateway; sandboxes never hold a model provider's key.
- **Outside services:** through connection kinds behind one interface (a git host kind, an MCP-with-OAuth kind); no
  vendor's name in the server, and no credential in a sandbox.

When a change would put a pool kind's, harness's or vendor's name into the server, the web app or the contracts, stop:
the contract is missing something. Add it to the contract (with a version and a feature flag) instead.

## Tests

Follow Roy Osherove's *The Art of Unit Testing*: tests are **trustworthy** (they fail only when the code is wrong),
**maintainable** (a change to the code breaks only the tests about it) and **readable** (a test reads as a statement
about the domain).

- **Name:** unit of work, scenario, expected behaviour, in the domain's words, e.g.
  `Suspend_WhenTheThreadIsIdle_RevokesTheThreadToken` or as a sentence that says all three.
- **One concern per test.** Several asserts are fine if they check one outcome; a test that says "and … and …" is
  several tests.
- **Arrange, act, assert**, in that order, once. No logic in a test: no `if`, loops or `switch`, no computing the
  expected value the way the code does.
- **Assert on outcomes** (a returned value, a stored event, a message sent), not on how the code got there. Stubs feed
  the code; at most one mock per test, and only where the outcome is a call to something else.
- **Isolated:** no order between tests, no shared state; each builds what it needs through factory methods and
  builders named in the domain's language (`AnIdleSandbox()`, `ThreadStartedBy(rosa)`), not a long shared setup.
- **Test files by bounded context and unit**, not by brief or round.
- **No wall-clock waits.** Wait on signals (a hub message, a row, a process exit), with a generous timeout.
- **Every bug fix starts with a test that fails** for the reason the bug happened (see Bugs).

## Rules for building with agents

- **Thin vertical slices.** Each phase has a demo sentence. Get the demo working end to end first, then harden.
- **Live-check every phase yourself** on a scratch server: two browser contexts signed in as two different people and a
  real runner with a real harness. Tests miss what a live check finds.
- **Screenshot the real app** for each phase into `docs/screens/<phase>-<what>.png`, and look at them.
- **Invented data only** in fixtures, seeds, screenshots and docs: Alex, Rosa, Sam, "Lumen Labs", #checkout-app.
  Never real people, companies or projects.
- **Design rules from day one:** theme tokens as CSS variables (dark and light), shared components in
  `web/src/components/ui/`, sentence case, "…" not "...", "Try again" not "Retry". Match the mockup's look. The design
  system (tokens, themes, type, sizes, shared parts, the refresh's patterns) is written down in `docs/design-system.md`:
  follow it, and update it in the same PR when you change a token or a shared part.
- **Security basics:** no passwords (standard OIDC, nothing vendor-specific; a person is the provider's issuer + subject,
  never the email), tokens stored hashed, cookies HttpOnly + SameSite=Lax, every API and hub method checks membership,
  authors come from the caller and never from the body.

## The dev machine (Ubuntu, 14 GB)

- **Memory:** cap heavy things (builds, browsers, servers):
  `systemd-run --user --scope -q -p MemoryMax=2500M -p MemorySwapMax=0 -- <cmd>`.
- **TMPDIR** under `~/.cache` (e.g. `export TMPDIR=$HOME/.cache/cowork-tmp`); `/tmp` is often full.
- **Ports:** CoWork's scratch servers use 5880–5889. Check a port is free (`ss -ltnpH "sport = :5880"`) and stop
  your own server by PID or port, never by name.
- **Long commands:** run them in the background and wait with `timeout 580 bash -c 'until …; do sleep 5; done'`;
  never start a command with `sleep`.
- **Playwright:** `PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64`. A working install is at
  `~/source/crumb/node_modules/playwright/index.mjs` (import it by path from a script outside the repo).
- **Containers:** rootless podman; use fully qualified images (`docker.io/library/…`). Published ports aren't
  reachable from the agent's shell; check from inside with `podman exec <name> wget -qS --spider http://127.0.0.1:<port>/`.
- **Harnesses here:** OpenCode 2.4.1 at `~/.weave/harnesses/opencode2/.opencode/bin/opencode` (`opencode acp`),
  Claude Code (`claude`) and Codex (`codex`) on PATH. **Don't touch `~/.weave`'s data or `~/.weave/fleet.db`**: they
  belong to the live Weave Fleet. Run harnesses for tests with a scratch `HOME`/`XDG_*` under `~/.cache/cowork-…`.
- **Models for live checks:** OpenCode's free models hit their usage limits. The user agreed (25 Nov 2026) that live
  checks use the GitHub Copilot subscription when it's signed in locally: `tests/live/lib.mjs` then links (never copies)
  `~/.local/share/opencode/auth.json` into the scratch home and uses `github-copilot/claude-haiku-4.5`.
  `OPENCODE_MODEL` picks another model; `OPENCODE_SIGN_IN=none` goes back to the free models.
