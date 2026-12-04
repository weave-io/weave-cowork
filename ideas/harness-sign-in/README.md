# Harness sign-in: subscriptions and keys, safely, for every harness

**Status:** shaping · **Contexts:** Agents, Sandboxing, Runners · **Updated:** 2026-12-04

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

## Unknowns

See the decisions on [the proposal page](../../mockups/cowork/harness-sign-in.html).

## Where it came from

- The user, 4 December 2026: "make it easy … to set up an agent pool … credentials … API key … subscription …
  simple, secure, safe, reliable, easy".
- [research.md](research.md): every harness's sign-in methods, ACP's authentication, the vendors' terms, and what others
  do.

## History

- 2026-12-04 · shaping · researched; proposal and decisions written.
