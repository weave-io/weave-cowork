# Harness sign-in: subscriptions and keys, safely, for every harness

**Status:** agreed (slice 1: model providers and Claude Code) · **Contexts:** Agents, Sandboxing, Runners · **Updated:** 2026-12-14

**In one line:** whichever harness an agent runs (Claude Code, Codex, OpenCode, Copilot CLI, Gemini CLI), it gets its
models through a credential CoWork never exposes. That's the company's key behind CoWork's gateway for team agents, and
the person's own sign-in for personal agents. Setting either up takes one screen.

## Why

CoWork doesn't build harnesses; it runs the ones people already use, and each one signs in its own way. Enterprises
will use API keys or their cloud's model service. Smaller teams want to use the subscriptions they already pay for, and
a subscription often works only through its own vendor's harness. Today only OpenCode runs in sandboxes, and the
gateway speaks only the OpenAI API. There's no way to tell a person "your agent needs signing in". The server's model
key is stored as plain text in the database, and its backups copy it.

## What it could look like

1. **Alex, an admin, adds the company's Anthropic key** in Server settings → Models. CoWork checks the key, stores it
   encrypted, and says which harnesses can use it: Claude Code and OpenCode.
2. **Alex makes a team agent, "reviewer", on Claude Code.** CoWork starts each of its sandboxes with Claude Code pointed
   at CoWork's gateway, and a token for that thread only. The key never enters the sandbox. Every call is counted
   against the thread, the project's budget and the person who started it.
3. **Rosa adds her own personal agent on Codex**, on her laptop, using her ChatGPT plan. When the runner starts it,
   Codex says it isn't signed in (ACP `auth_required`). CoWork shows Rosa, and only Rosa, a card: "Codex on rosa-mbp
   isn't signed in. Run `codex login` there, then Check again." CoWork never sees her sign-in.
4. **Sam tries to use Alex's subscription for a team agent.** CoWork doesn't offer it: team agents use company
   credentials only, because the vendors' terms don't allow one person's plan to answer for others.

## How it fits CoWork

- **Agents:** a team agent's harness is a choice from **harness profiles** the runner knows: OpenCode, Claude Code,
  Codex, Copilot CLI, Gemini CLI. Each profile knows how to point its harness at the gateway (base URL, token variable,
  config file) and which gateway API it needs. The server knows a profile by name only; how to point a harness at the
  gateway stays in the runner (rule 1).
- **Sandboxing:** a sandbox template per profile, with the harness version pinned. The gateway answers in the shapes
  harnesses speak: OpenAI chat (built), Anthropic messages (for Claude Code), OpenAI responses (for Codex), and later
  Gemini. A thread token is the only credential in a sandbox, as today.
- **Model providers** (server settings): an API key for Anthropic, OpenAI, OpenRouter or any OpenAI-compatible address,
  and later Bedrock, Vertex and Azure. Stored encrypted (ASP.NET Data Protection), never returned to the browser,
  checked when it's added.
- **Runners:** a personal agent's harness keeps using its owner's own sign-in on their machine. The runner reads ACP's
  `authMethods` and `auth_required` (and `auth/status` when harnesses support it) and reports "needs signing in" to the
  server. The server shows that only to the owner. No credential travels.
- **What stays:** the pool protocol, thread tokens, budgets, and the egress proxy. Credential placeholders at the proxy,
  for git pushes and other services, are a separate idea.

## New words

- **harness profile:** what CoWork knows about running one harness: its sandbox template, how to point it at the
  gateway, and its sign-in methods.
- **model provider credential:** the server's key for one model provider. "Model provider" is already settled.
- **needs signing in:** the state of a personal agent whose harness isn't signed in on its machine.

## Decided

On 14 December 2026 the user decided, from [the proposal page](../../mockups/cowork/harness-sign-in.html):

- **Your own plan** (Claude, ChatGPT) reaches team agents only as **your own sign-in**: the vendor's own harness, signed in by
  you through the vendor's own flow, in a volume only your sandboxes mount, in threads only you prompt (option 2A). A later
  slice, with its own prototype.
- **Copilot** reaches team agents through **CoWork as a GitHub App**: an organization install for everyone, and each person's own
  authorization (1A). It replaces "GitHub Copilot on this machine". A later slice, with its own prototype.
- **Claude Code and OpenCode first**; Codex, Copilot CLI and Gemini CLI later.
- **The first slice** is several model providers in Server settings → Models, the gateway speaking Anthropic's messages API, and
  Claude Code in sandboxes. Its prototype is [model-providers.html](../../mockups/cowork/model-providers.html), and the same day
  the user chose its five options (1A 2A 3A 4A 5A, step 7):
  1. Several model providers; each team agent picks one.
  2. No translation between Anthropic's and OpenAI's APIs: a provider that doesn't serve a harness's API is shown greyed, with why.
  3. One sandbox template per harness (`cowork-sandbox-claude-code` beside `cowork-sandbox-opencode`).
  4. Built-in harnesses plus "Your own image" (today's harness command and image, OpenAI's API); existing team agents become
     OpenCode 2.4.1 or "Your own image".
  5. On taron, the user's own proxy (CLIProxyAPI on andromeda, over Tailscale) as an Anthropic-compatible address, for live checks
     while they're its only person.

The planned change is `modelProviders` in [the architecture model](../../docs/architecture/model/proposals/model-providers.c4), its
board is [model-providers.html](../../docs/architecture/event-model/model-providers.html), and the build brief is
[docs/build/model-providers.md](../../docs/build/model-providers.md).

Tried on 14 December 2026: `@agentclientprotocol/claude-agent-acp` 0.117.1 runs under node or bun; with `ANTHROPIC_BASE_URL` and
`ANTHROPIC_AUTH_TOKEN` it offers no sign-in methods and makes one streaming `POST {base}/v1/messages?beta=true` per turn with the
token as a bearer, its usage in `message_start` and `message_delta`. It needs Claude Code's native binary (about 287 MB).

On 17 December 2026 the user asked for their own Copilot plan in team agents now, ahead of the GitHub App, and chose from
[copilot-on-this-machine.html](../../mockups/cowork/copilot-on-this-machine.html) (1A 2A):

- **"Your Copilot plan, on this machine"** comes back to both add screens (Server settings → Models and New agent → Models) as a
  fifth kind, under the stored kind `github-copilot`. It needs no key: the server reads the GitHub Copilot sign-in OpenCode keeps on
  its own machine (`~/.local/share/opencode/auth.json` or `COWORK_COPILOT_AUTH`), as `CopilotKind` already does, and the sign-in never
  reaches a sandbox. Before adding, it says whose plan it is (the GitHub login and plan, when GitHub says) and that every team agent on
  it spends that plan; when the machine isn't signed in, it says to run `opencode auth login` there as the user CoWork runs as.
- **1A:** it's always offered to admins, however many people the server has, saying whose plan it is.
- **2A:** when others can give its agents work, it keeps working; Server settings → People (with the invite link) and Models say
  whose plan the team agents use. In the list it's checked like any provider (it gains Check again) and carries a "<login>'s own
  plan" pill instead of "Only while you're the only person here".
- OpenAI's chat API only, so OpenCode team agents can use it and Claude Code ones can't, as before. The GitHub App route stays decided
  and comes later; this kind then goes, or stays for one-person servers.

## Where it came from

- The user, 4 December 2026: "make it easy … to set up an agent pool … credentials … API key … subscription …
  simple, secure, safe, reliable, easy".
- [research.md](research.md): every harness's sign-in methods, ACP's authentication, the vendors' terms, and what others
  do.

## History

- 2026-12-04 · shaping · researched; proposal and decisions written.
- 2026-12-14 · agreed · own plans as your own sign-in, Copilot as a GitHub App; slice 1 (model providers and Claude Code) prototyped and its five options chosen.
- 2026-12-17 · agreed · your own Copilot plan on the server's machine offered again for team agents, saying whose plan it is (1A 2A).
- 2026-12-17 · built · your own Copilot plan on the server's machine: offered again in both add screens with no key, saying whose plan it is
  (GitHub's login and plan) or how to sign the machine in; checked like any provider in Models, with a "<login>'s own plan" pill; People tells
  admins whose plan the team agents use.
