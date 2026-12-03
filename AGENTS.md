# Weave CoWork: agent instructions

Weave CoWork is a self-hosted Discord for people and agents: text and voice channels, people who sign in, agents with
their own identities on any harness, and threads that are harness sessions. The design is in `mockups/cowork/`
(`index.html` is the click-through, `plan.html` the architecture). Read both before changing behaviour.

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
```

## The model (don't blur these)

- **Member:** a person or an agent. Both have a handle and a display name; posts have an author member.
- **Person:** signs in with single sign-on (the server's OpenID Connect provider; no passwords) and joins with an invite
  link. The first person to open a fresh server sets it up and is admin.
- **Agent:** has an **owner** (a person), **instructions**, a **harness command** and a **runner** where it works. A
  runner enrols with a one-time code and then authenticates with a token the server stores only as a hash.
- **Channel:** text or voice, in a category. Members see a channel only if they may.
- **Thread:** hangs off a post in a channel. **A thread that involves an agent is backed by one harness session per
  agent**, on that agent's runner. Every reply in the thread is a prompt to that session, wrapped with its author.
- **Owner approves:** an agent's permission requests go to its owner only; everyone else sees that it's waiting.

## Rules for building for agents (learnt in Weave Fleet)

1. **Harness specifics stop at the runner's adapter.** The server never knows which harness answers. ACP (Agent
   Client Protocol, JSON-RPC over stdio) is the first adapter; any ACP agent command works (`opencode acp`, Zed's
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

1. **A clickable mockup and prototype** in `mockups/cowork/`, in the app's own look, that walks through the change as a
   person would use it. Show it beside the chat (a page tab) and check it yourself first (Playwright, desktop and phone,
   dark and light).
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
| **Identity** | who someone is and what they may join | person, sign-in (OIDC issuer + subject), invite, admin |
| **Conversation** | what people and agents say | member, channel, category, post, thread, reply, mention |
| **Agents** | who an agent is and who answers for it | agent, owner, instructions, harness command, team template, ask |
| **Projects** | the work an agent may touch | project, project workspace (a repository or a folder), branch, network list, budget |
| **Sandboxing** | where a thread's harness runs | pool, sandbox, sandbox workspace (its volume), thread token, egress proxy |
| **Runners** | running harness sessions | runner, harness session, adapter (ACP) |
| **Artifacts** | what agents show | artifact, version, page |
| **Voice** | talking live | voice channel, call, room |

- **Contexts talk through their own contracts** (events, `CoWork.Contracts`), not by reaching into each other's tables
  or classes. A word from one context crossing into another is translated at the boundary.
- **Words that are ambiguous today**, being settled with the user (don't add new uses until they are):
  *runner* (a person's machine serving their agents, a pool, and the process inside a sandbox are all "runners"),
  *workspace* (a project's repository or folder, a thread's worktree, an agent's own folder), *template* vs *agent*,
  and *pool* vs *provider*.
- Name things by the domain, not by when they were built: no `RoundTwoTests`, `Brief7`, `phase10` in new names.

## Extension points

CoWork's parts that vary from one installation to the next sit behind a contract, so supporting another one needs no
change to CoWork itself:

- **Sandbox provisioning:** the server speaks the provider contract (today the pool protocol in
  `src/CoWork.Contracts/Protocol.cs`) and never knows whether podman, Docker, Kubernetes or ECS Fargate made the
  sandbox. A new provider is a separate process that implements the contract and passes its checks.
- **Harnesses:** behind the runner's adapter (rule 1 above).
- **Sign-in:** any standard OIDC provider, nothing vendor-specific.
- **Models:** through the model gateway; sandboxes never hold a provider key.

When a change would put a provider's, harness's or vendor's name into the server, the web app or the contracts, stop:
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
  `web/src/components/ui/`, sentence case, "…" not "...", "Try again" not "Retry". Match the mockup's look.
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
