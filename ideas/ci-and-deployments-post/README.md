# CI and deployments that post as themselves

**Status:** seed · **Contexts:** Identity, Conversation · **Updated:** 2026-12-03

Fleshed out in [automations](../automations/README.md) (prototype, 14 Dec 2026).

**In one line:** a CI run, a deployment or any service with its own OIDC token can post in the channels it's allowed
into, with no secret stored anywhere: CoWork trusts its issuer, and a grant says what it may do where.

## Why

Deploy notices, failing builds and release notes belong in project channels, and agents can act on them (see
[agents that start themselves](../agents-that-start-themselves/README.md)). Today only people and agents can post,
and handing a CI job a person's or an agent's token would be wrong on both counts.

## What it could look like

1. An admin adds a grant: workflows in `lumen/checkout-app` on `main` may post in #deploys.
2. The deploy workflow posts "checkout-app 3f9a1c2 is live" with its job's own OIDC token. No token is stored in CoWork
   or in the repository.
3. The post shows as "checkout-app CI". A pull request's run (whose workflow anyone opening a pull request can change)
   matches no grant unless the admin adds one on purpose.

## How it fits CoWork

- **Identity:** standard OIDC, nothing vendor-specific. A grant names an issuer and the claims to match, with presets
  for common issuers. It's a third kind of caller, besides people and agents.
- **Conversation:** it isn't a member (members are people and agents), so it needs its own word. Whether it can
  mention an agent and start its turn is an unknown.

## New words

- **service** (proposed): a caller that's neither a person nor an agent, known by its OIDC issuer and claims.
- **grant** (proposed): what a service may do, channel by channel.

## Unknowns

1. **Can a service start an agent's turn** by mentioning it? Recommend no; use a trigger instead, so a lead decides.
2. **What it may do.** Post only (recommended), or read too.
3. **Which issuers to preset.** GitHub Actions and GitLab CI first.

## Where it came from

- Vercel board's identity and grants (`packages/board/docs/01-board/03-identity.md`, `09-access.md`); see
  [sources/vercel-board.md](../sources/vercel-board.md).

## History

- 2026-12-03 · seed · written down from the comparison with Vercel board.
- 2026-12-14 · seed · fleshed out, with a prototype and its unknowns, in [automations](../automations/README.md).
