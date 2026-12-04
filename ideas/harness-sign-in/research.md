# Research: how harnesses sign in, and what CoWork may do with it

Researched 4 December 2026 for [harness sign-in](README.md). Vendor docs mostly carry no date; "read 4 Dec" means read
then. Anything inferred rather than found is marked *(inferred)*.

## 1. Harnesses: how each signs in, headless, and whether the secret can stay outside the sandbox

| Harness | Ways it signs in | Headless in a container? | Secret outside the sandbox? |
|---|---|---|---|
| **Claude Code** ([auth](https://code.claude.com/docs/en/authentication)) | In order of precedence: Bedrock, Vertex or Foundry (`CLAUDE_CODE_USE_*`); `ANTHROPIC_AUTH_TOKEN` (a bearer token, "when routing through an LLM gateway"); `ANTHROPIC_API_KEY`; an `apiKeyHelper` script; `CLAUDE_CODE_OAUTH_TOKEN` from `claude setup-token`; `/login` with a subscription. The sign-in is kept in `~/.claude/.credentials.json`. | Yes with a key, a bearer token, a helper or a setup-token. A setup-token lasts a year and can only make model requests. A setup-token returned through `apiKeyHelper` fails with 401 ([#97350](https://github.com/anthropics/claude-code/issues/97350)). | **API key: yes.** `ANTHROPIC_BASE_URL` points at a gateway, and the sandbox gets a per-thread `ANTHROPIC_AUTH_TOKEN`. Anthropic recommends exactly this ([secure deployment](https://code.claude.com/docs/en/agent-sdk/secure-deployment)). **Subscription:** only by swapping a placeholder at a TLS-terminating proxy, which is undocumented, and the terms forbid it (§3). |
| **Codex CLI** ([auth](https://learn.chatgpt.com/docs/auth)) | ChatGPT sign-in (browser, or device code in beta); an API key (`codex login --with-api-key`); Enterprise access tokens (`CODEX_ACCESS_TOKEN`). Kept in `~/.codex/auth.json` (plain text), the keyring, or nowhere (ephemeral). Custom model providers take `env_key` and a credential helper. ACP through [codex-acp](https://github.com/agentclientprotocol/codex-acp), with ChatGPT, API key and "custom OpenAI-compatible gateway" methods. | Yes. "API keys are still the recommended default for automation." ChatGPT sign-in in CI is "advanced… for trusted private automation". Its refresh tokens rotate and are written back to the file. | **API key: yes**, through a custom provider or the gateway method. **ChatGPT tokens** rotate on refresh, so they're hard to keep behind a proxy *(inferred)*. |
| **OpenCode** v2 ([providers](https://opencode.ai/docs/providers/)) | `/connect` or `opencode auth login <provider>`. Keys and OAuth tokens are kept in SQLite (`opencode.db`); the old `auth.json` is read once, when migrating. Environment variables are read but not saved. A provider's `baseURL` can point at a proxy. Subscriptions: Copilot (device OAuth) and ChatGPT Plus/Pro. A Claude plan works only through its "Claude Agent" provider, which runs Claude Code itself. ACP advertises an `opencode-login` method. | Through environment variables or the cloud's own credentials. "API-key entry and provider forms require an interactive terminal." | **API keys: yes**, through `baseURL` and an environment key; CoWork does this today. Copilot and ChatGPT sign-ins live in its database, inside the sandbox. |
| **GitHub Copilot CLI** ([auth](https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/authenticate-copilot-cli)) | OAuth (browser or device), kept in the keychain or `~/.copilot/config.json`; `COPILOT_GITHUB_TOKEN` > `GH_TOKEN` > `GITHUB_TOKEN`; a fine-grained personal access token with "Copilot Requests"; bring your own key with `COPILOT_PROVIDER_BASE_URL` and `COPILOT_PROVIDER_API_KEY`, no GitHub account needed. | Yes. The docs recommend environment variables with a fine-grained token for CI. | **Bring your own key: yes.** A Copilot token would need a TLS-terminating proxy *(inferred)*. |
| **Gemini CLI** ([auth](https://geminicli.com/docs/get-started/authentication/)) | Sign in with Google; `GEMINI_API_KEY`; Vertex (application default credentials, a service account, or `GOOGLE_API_KEY`). `GOOGLE_GEMINI_BASE_URL` and `GOOGLE_VERTEX_BASE_URL` set the address. For the unpaid tier and Google One, it was replaced by Antigravity CLI on 18 June 2026. | Yes. | **API key or Vertex: yes**, through the base URL. In ACP mode a custom address was ignored ([#16504](https://github.com/google-gemini/gemini-cli/issues/16504)); whether that's fixed is unknown. |
| **Pi** ([providers](https://github.com/earendil-works/pi/blob/v0.86.1/packages/coding-agent/docs/providers.md)) | `/login` with OAuth for Claude, ChatGPT, Copilot and others, kept in `~/.pi/agent/auth.json`; API keys from a flag, the file, the environment or `models.json`. | Yes with API keys *(inferred)*. | API keys through custom providers. ACP only through community adapters, not checked. |
| **Cursor CLI → Grok Build** | `CURSOR_API_KEY` / `CURSOR_AUTH_TOKEN`. On 30 November 2026 it became the Grok Build CLI ([docs](https://docs.grok.com/build/cli/headless-scripting#acp)), whose ACP advertises `xai.api_key` and a cached token. | Yes with keys. | **No:** it bills through its own service *(inferred)*. |
| **Amp** ([execute mode](https://ampcode.com/docs/cli/execute-mode)) | `amp login` (a session that lasts under an hour); `AMP_API_KEY` or a service account's key for scripts. | Yes with `AMP_API_KEY`. | **No:** it bills through its own service. |

## 2. ACP and authentication

- [ACP v1](https://agentclientprotocol.com/protocol/v1/authentication): `initialize` returns `authMethods`, each of type
  `agent` or `terminal`.
  - `agent`: the agent runs its own sign-in when the client calls `authenticate`.
  - `terminal`: the client starts the agent's own command again, with the given arguments, in an interactive terminal.
  - Requests that need a sign-in fail with `auth_required`.
- [Terminal Auth RFD](https://agentclientprotocol.com/rfds/auth-methods) (completed 20 August 2026): an `env_var` method was
  dropped "because it assumes the Client owns the Agent process, which doesn't work for remote transports".
  **ACP has no way to hand an agent a credential.** Credentials arrive beforehand, through the environment, files or
  config.
- [v2](https://agentclientprotocol.com/protocol/v2/authentication) renames these to `auth/login` and `auth/logout`. A draft
  [`auth/status`](https://agentclientprotocol.com/rfds/get-auth-state) says whether the agent is signed in.
- The [ACP registry](https://blog.jetbrains.com/ai/2026/01/acp-agent-registry/) (JetBrains and Zed, 28 January 2026) lists only
  agents that offer agent or terminal sign-in.
- In Zed, each external agent "owns its own login, billing" ([Zed docs](https://zed.dev/docs/ai/external-agents)).

## 3. What the subscriptions' terms allow

- **Anthropic** ([Claude Code legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)):
  - Hosting Claude Code in "agent infrastructure requires … our Commercial Terms", and "Each end user must authenticate
    with their own Anthropic API key, Claude subscription plan credentials, or 3P inference provider credential."
  - "Developers may not collect, store, or intermediate Claude.ai credentials or session tokens — sign-in to a Claude
    account must complete through Anthropic's own flow."
  - It does not restrict "configuring an API key in a development environment, secrets manager, or machine image for
    use by the customer's own authorized users", nor "an end user … signing in to the unmodified Claude Code binary with
    their own Claude subscription, including where a platform hosts Claude Code".
  - "The Claude Code binary must not be modified."
  - Plans' limits "assume ordinary, individual usage".
  - The [Consumer Terms](https://www.anthropic.com/legal/consumer-terms) say: "You may not share your Account login
    information … with anyone else."
- **OpenAI:**
  - "You may not share your account credentials or make your account available to anyone else"
    ([terms](https://openai.com/policies/row-terms-of-use/)).
  - Codex: "The right way to authenticate automation is with an API key." ChatGPT sign-in is only for "trusted private
    automation", and "Do not share the same file across concurrent jobs or multiple machines."
  - "Sign in with ChatGPT" for other products (29 September 2026) is the one way OpenAI sanctions using a subscription in
    another product. It was in limited preview at the time *(secondary source)*.
- **GitHub** ([terms](https://docs.github.com/en/site-policy/github-terms/github-terms-of-service)):
  - "A single login may not be shared by multiple people."
  - "You may not share API tokens to exceed GitHub's rate limitations."
  - It officially supports using a Copilot Pro, Pro+, Business or Enterprise subscription in OpenCode
    ([changelog, 16 January 2026](https://github.blog/changelog/2026-01-16-github-copilot-now-supports-opencode/)).
- **Google:** using Gemini CLI's OAuth from third-party software "is a violation"
  ([ToS](https://github.com/google-gemini/gemini-cli/blob/main/docs/resources/tos-privacy.md)), enforced since 18 March 2026.
- **Not found anywhere:** whether one person's subscription may power an agent that answers several people. Every
  no-sharing clause points to no *(inferred)*.

## 4. What others do

- **Claude Code on the web:** always the user's own subscription. The sandbox gets a scoped credential, and a proxy swaps
  it for the real GitHub token.
- **Claude Code's GitHub Action:** `ANTHROPIC_API_KEY`, or a setup-token as a repository secret.
- **Anthropic's Claude apps gateway** (self-hosted by companies): people sign in through the company's OIDC provider, the
  gateway holds the key, tokens last an hour, and there are limits per person and group.
- **Codex cloud:** secrets go to setup scripts only, and are removed before the agent runs; now "network secrets" are
  swapped in at the proxy.
- **GitHub Copilot's cloud agent:** Claude and Codex agents paid for through Copilot, in Actions runners behind a firewall.
- **Coder's AI Gateway:** Claude Code points `ANTHROPIC_BASE_URL` at Coder and signs in with the person's Coder token.
  Central keys by default, each person's own key optionally, use attributed per person, and "LLM API keys never enter
  workspaces".
- **LiteLLM:** virtual keys with a budget per person. Its pass-through for Claude Code's own OAuth token may count as
  "intermediating".
- **Vibe Kanban and Conductor:** run the person's own logged-in CLI. A pitfall: an inherited `ANTHROPIC_API_KEY` silently
  wins over the subscription.
- **CLIProxyAPI** and similar tools that turn a subscription into an API: users report bans, and OpenAI says it doesn't
  support them. This is the anti-pattern.

## 5. Keeping credentials out of sandboxes

- **Anthropic:** "run a proxy outside the agent's security boundary that injects credentials". A base URL lets the proxy
  see requests without TLS interception; other HTTPS services need a TLS-terminating proxy and a certificate authority
  the sandbox trusts.
- **Placeholders swapped at egress, bound to a host:** Vercel Sandbox, Deno Sandbox, Azure Container Apps sandboxes and
  Agent Substrate all do this.
- **What goes wrong:**
  - **Refresh races:** subscription refresh tokens are single use, so parallel processes sharing one sign-in log each
    other out ([#24317](https://github.com/anthropics/claude-code/issues/24317)).
  - **Files:** agents that need an OAuth token in a file don't fit header-only injection
    ([Agent Substrate #4191](https://github.com/agent-substrate/substrate/issues/4191)).
  - **Silent no-ops:** without TLS interception, a placeholder is sent unchanged and nothing says so.
  - **Placeholders in a request body** to an allowed host can be used to pull the real secret out.
  - **Inherited environment variables:** anything the agent runs can read them.
  - **Plain-text sign-in files** such as `~/.codex/auth.json`.

## 6. Follow-up (4 December 2026): Copilot seats, personal Claude plans, "who asked pays"

### Copilot Business and Enterprise

- **Terms:** they now fall under GitHub's Generative AI Services Terms; the Copilot product terms were deprecated on 5 March
  2026. Neither version has a clause on third-party clients or automation. GitHub's terms do say: "a single login may not
  be shared by multiple people", and a seat is "a license for one user".
- **The sanctioned ways for an app to use Copilot:**
  - **The Copilot SDK** (generally available 2 June 2026) embeds Copilot's own agent runtime. Your own OAuth app "make[s]
    Copilot API requests on behalf of users who authorize your app", with a `gitHubToken` per session for several users on
    one server ([auth](https://github.com/github/copilot-sdk/blob/main/docs/auth/authenticate.md)).
  - **Server-to-server** (generally available 3 December 2026): a GitHub App installed in the organization, with
    "Copilot Requests", gets 1-hour tokens "billed to the organization where the app is installed", with the organization's
    model policies and budgets ([changelog](https://blog.github.com/changelog/2026-12-03-github-copilot-server-to-server-authentication-is-now-generally-available/)).
  - Both drive Copilot's own runtime. Calling Copilot's model endpoint directly from another harness is undocumented, and
    reachable only through reverse-engineered proxies that warn of suspension *(inferred)*.
- **Billing:** premium requests ended on 1 June 2026, replaced by AI credits. Business gets 1,900 a month per seat and
  Enterprise 3,900, **pooled across the organization**.
- **OpenCode:** GitHub officially supports Copilot plans in it, through OpenCode's own OAuth app.
- **GitHub Models:** retired on 30 July 2026, so it's no longer a route.

### Personal Claude plans

- **Anthropic's rules:** "developers may not collect, store, or intermediate Claude.ai credentials or session tokens."
  Allowed: "an end user … signing in to the unmodified Claude Code binary with their own Claude subscription, including
  where a platform hosts Claude Code."
- **A plan routed by CoWork's gateway** conflicts with that *(inferred)*.
- **CLIProxyAPI** hardcodes Claude Code's own OAuth client id, so it presents itself as Claude Code. Anthropic bills such
  traffic as **extra usage** ("Third-party apps now draw from your extra usage, not your plan limits",
  [#2599](https://github.com/router-for-me/CLIProxyAPI/issues/2599)). Google bans accounts using it; OpenAI calls it
  unsupported.

### "Who asked pays" elsewhere

- **Coder's AI Gateway:** "a user's own credential takes precedence over the provider's for that user's requests". It
  covers ChatGPT and Copilot OAuth tokens per user, not Claude.
- **Copilot's cloud agent:** use is billed to the person who asked, or to the organization.
