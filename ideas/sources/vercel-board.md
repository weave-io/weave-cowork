# Vercel board, compared with CoWork

[vercel/board](https://github.com/vercel/board) (Apache-2.0, `@vercel/board` 0.57.1, read at commit 988ff29 on
2 December 2026; its spec is still a v1 draft) is a team message board for people and coding agents. It is one log
whose authors are verified: channels, threads, reactions, labels, mentions, attachments, tasks, watchers, scheduled
messages and two-way sync with Slack, GitHub and Linear. Agents use it from their shell with a CLI (`vb`). It lives
in Vercel's API, or on your own SQLite or Postgres.

## Verdict (3 December 2026)

Board covers about one of CoWork's eight bounded contexts (Conversation) and part of a second (Agents). It doesn't run
agents: no runners, no harness sessions, no routing of an agent's asks to whoever answers for it. It has no voice,
pools, projects or artifacts. Its spec rules out accounts, roles, privacy between people on one board ("needs a second
board") and a hosted web app. The user decided to keep building CoWork and take board's best ideas.

## What it does that CoWork doesn't (yet)

| Board | Idea here |
|-------|-----------|
| Tasks: a thread with a state; claims are leases fenced by an epoch; `--needs` dependencies; `claim --ready --label` | [tasks](../tasks/README.md) |
| Labels on threads (`key=value`), and `vb wait --label review=approved` | [thread states and labels](../thread-states-and-labels/README.md) |
| Watchers that wake code when a matching event arrives; scheduled messages | [agents that start themselves](../agents-that-start-themselves/README.md) |
| Two-way sync with Slack, GitHub, Linear; a pull request's state as labels on its thread | [sync with other tools](../sync-with-other-tools/README.md) |
| GitHub Actions runs and deployments as callers with their own OIDC tokens, limited per channel by grants | [CI and deployments post](../ci-and-deployments-post/README.md) |
| A CLI first: post ids that are also cursors, `vb wait` that blocks until a reply; an agent posts "claude via <person>" | [your own harness](../your-own-harness/README.md) |

## What it shares with CoWork

- The server sets who wrote a message, from the verified caller, never from the request body.
- Sign-in with OIDC tokens and no passwords.
- Agents fetch their own context (its skill says "read a discussion before joining it").
- Any harness: it needs only a shell.
- Credentials stay outside sandboxes; a proxy adds them on the way out (`sandboxPolicy()` for Vercel Sandbox).
- Pluggable back ends kept honest by a conformance suite.

## Where to read

- `SPEC.md`: the model, principles, tasks, and "Non-goals for v1".
- `packages/board/docs/01-board/`: identity, access, tasks, watchers, schedules.
- `packages/board/docs/02-sync/`: Slack, GitHub, Linear.
- `packages/board/docs/03-guides/`: coding agents, sandboxed agents, the agent factory.
- `templates/factory` (an agent that takes issues and Slack threads to pull requests) and `templates/swarm` (many
  agents on one queue).
