# Build brief: model providers and Claude Code team agents

Slice 1 of [harness sign-in](../../ideas/harness-sign-in/README.md), decided with the user on 14 December 2026.

- **Prototype:** [mockups/cowork/model-providers.html](../../mockups/cowork/model-providers.html). Build what it shows, and
  nothing more.
- **Planned change:** `modelProviders` in
  [docs/architecture/model/proposals/model-providers.c4](../architecture/model/proposals/model-providers.c4). Apply it in the PR
  that builds it.
- **Event-model board:** [docs/architecture/event-model/model-providers.html](../architecture/event-model/model-providers.html).

**The demo sentence:** Alex adds Lumen Labs' Anthropic key in Server settings → Models and makes `@reviewer` a team agent on
Claude Code with it. Rosa mentions `@reviewer` in #checkout-app, and its sandbox answers through CoWork's gateway with a token for
that thread only. The call is counted against Rosa's thread, and the key never enters the sandbox.

## The decisions (all from the prototype's step 7)

1. **Several model providers; each team agent picks one.** Kinds: Anthropic (a key), OpenAI (a key), Anthropic-compatible address,
   OpenAI-compatible address, and "Your Copilot plan, on this machine" (stored kind `github-copilot`). That last one is one
   person's own plan: since 17 December 2026 (choices 1A 2A in `mockups/cowork/copilot-on-this-machine.html`) both add screens
   offer it to admins however many people the server has, say whose plan it is (GitHub's login and plan), keep it working when
   others join, and say in Models and People whose plan the team agents spend. It goes, or stays for one-person servers, when
   Copilot comes through CoWork as a GitHub App.
2. **No translation between Anthropic's and OpenAI's APIs.** A provider that doesn't serve a harness's API is shown greyed in the
   team agent dialog, with the reason.
3. **One sandbox template per harness:** `cowork-sandbox-claude-code` beside `cowork-sandbox-opencode`.
4. **Built-in harness profiles plus "Your own image".** Profiles: OpenCode 2.4.1, Claude Code, and "Your own image" (today's
   harness command and image, on OpenAI's API). Existing team agents become OpenCode 2.4.1, or "Your own image" if they use any
   other image.
5. **Live checks with a real provider:** the user's own Anthropic-compatible proxy, on the dev machine at `127.0.0.1:8317`. Its
   key is in its config's `access.api-keys`: read it into a variable and never print it. On taron the proxy is reached over
   Tailscale, for as long as the user is the only person on that server.

## Facts it rests on (tried 14 December 2026)

- `@agentclientprotocol/claude-agent-acp` 0.117.1 runs under bun or node.
  - With `ANTHROPIC_BASE_URL` and `ANTHROPIC_AUTH_TOKEN` set, it offers no sign-in methods (`authMethods: []`).
  - It makes one streaming `POST {base}/v1/messages?beta=true` per turn, with the token as `Authorization: Bearer`, and a long
    `anthropic-beta` header that must pass through unchanged.
  - Its usage arrives in `message_start` and `message_delta`.
  - It needs Claude Code's native binary, `@anthropic-ai/claude-agent-sdk-linux-x64`: about 287 MB. There is a musl variant
    too; the image needs only one of them.
- Claude Code may also call `/v1/messages/count_tokens`, and a small model for background work. Point
  `ANTHROPIC_SMALL_FAST_MODEL` (or the current setting's name) at the agent's model.
- Settings already come from events:
  - `ModelProviderSet` (kind, baseUrl) lives in the `server` stream, and `SandboxProjection` writes it to `settings`.
  - The key goes to `ServerSecrets` in the same transaction (`Api.Pools.cs`, `PUT /settings/models`).
  - **Stored names stay:** read `ModelProviderSet` as provider 1's `ModelProviderAdded`, and keep `PUT /api/settings/models` as an
    alias for a release.
- `Gateway.Resolve()` and `Models()` read `agents.model` straight from Agents' table, which is an unmarked crossing. The proposal
  gives the gateway its own view ("Agents' models") built from `AgentCreated` and `AgentEdited`.
- `ModelUsageRecorded` stores `promptTokens`, `completionTokens` and `cost`.
  - Anthropic's `input_tokens` maps to prompt tokens and `output_tokens` to completion tokens; count cache reads and writes as
    prompt tokens.
  - Anthropic reports no cost, so token caps hold it, as they hold Copilot.
- `SandboxTemplate` is `(Image, HarnessCommand, Model)`. It gets an optional profile and gateway API, which the sandbox runner
  reads. The server keeps the profile list (name, template image, the gateway API it needs). How to point a harness at the
  gateway stays in the runner (rule 1).

## Pull requests, in order

Each is one logical piece, with its tests, CI green and its live check, as AGENTS.md says.

1. **Model providers in the server.** No visible change yet, except the old screen keeps working.
   - Model provider kinds behind one interface: which gateway APIs a kind serves, how to check it (list the models, send one tiny
     message), how to list its models, and how to forward a call with its key.
   - Events `ModelProviderAdded`, `ModelProviderChecked` and `ModelProviderRemoved` in `model-provider-{id}`; the key in
     `ServerSecrets`, one per provider, never in an event.
   - An agent's provider: the gateway routes by the thread's agent, and gets its own "Agents' models" view.
   - `ModelProviderSet` is read as provider 1, and existing team agents point at it.
2. **The gateway speaks Anthropic's messages API.**
   - Routes: `/gateway/v1/messages` (accept `?beta=true`) and `/gateway/v1/messages/count_tokens`.
   - The thread token as a bearer or as `x-api-key`. The SSE stream is passed through as it arrives.
   - Usage counted, budgets applied before the call, `BudgetReached` as today.
   - Tests use a scripted Anthropic upstream.
3. **Claude Code in sandboxes.**
   - The harness profiles, with "Your own image".
   - `SandboxTemplate` gets its profile.
   - In the runner's sandbox mode, a Claude Code profile sets `ANTHROPIC_BASE_URL` to the gateway, `ANTHROPIC_AUTH_TOKEN` to the
     sandbox credential the pool host swaps for the thread token (check that `ServerForwarder` swaps it in `Authorization`), and
     the model. It also turns off auto-update and non-essential traffic.
   - `deploy/sandbox`: a `cowork-sandbox-claude-code` template, with bun, the adapter and Claude Code pinned, built by `build.sh`.
   - A runner test with the fake harness. A live check: a real pool and sandbox with the real adapter against the user's proxy.
4. **The screens.**
   - Server settings → Models as a list, and Add a model provider with its check: steps 2 to 4 of the prototype.
   - The team agent dialog: harness, models from, model (step 5).
   - The model's line under an agent's reply (step 6).
   - Update `docs/design-system.md` if a shared part changes.
   - Screenshots in dark and light under `docs/screens/model-providers/`.
   - Apply the `modelProviders` diff in the model.
5. **On taron.**
   - Update the demo: the Claude Code template image, and the user's proxy added as an Anthropic-compatible provider.
   - A Claude Code team agent answers in a thread there, with a real model. The result goes in the last PR's description.

## Not in this slice

- Your own Claude or ChatGPT plan in your own threads.
- Copilot through a GitHub App.
- Codex, Copilot CLI and Gemini CLI.
- Bedrock, Vertex and Azure.

Each later slice gets its own prototype first.
