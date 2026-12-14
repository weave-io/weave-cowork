# Agents that start themselves

**Status:** seed · **Contexts:** Agents, Conversation · **Updated:** 2026-12-03

Fleshed out in [automations](../automations/README.md) (prototype, 14 Dec 2026).

**In one line:** a team agent can start a thread when something matching arrives in a channel, or at a set time,
without anyone mentioning it.

## Why

Today an agent works only when someone mentions it. Triage ("look at every new failure in #deploys"), digests
("Fridays at 16:00, the week's open pull requests") and check-ins ("every morning, the pull requests you opened")
need agents that start themselves. scribe's weekly digest needs it too.

## What it could look like

1. A lead opens the triage agent's settings in Lumen Labs' project and adds a trigger: "start when a post in #deploys
   has `status=failed`".
2. A failed deploy is posted. The agent starts a thread on that post, as if mentioned, and the thread says "started by
   the trigger on #deploys".
3. Another trigger runs on a schedule: "Fridays at 16:00". It starts a thread in #checkout-app with the week's digest.

## How it fits CoWork

- **Agents** owns triggers, as part of a team agent's enablement in a project.
- **Who answers:** for a team agent, the person who started the thread answers. A triggered thread has no such person,
  so it falls to the project's leads.
- The loop limit and the project's budget apply as to any thread.

## New words

- **trigger** (proposed): what starts an agent without a mention, on a match or on a schedule.

## Unknowns

1. **Who answers for a triggered thread?** The project's leads (recommended), or a person named on the trigger.
2. **Who may add triggers?** Leads (recommended), or anyone in the project.
3. **Limits.** At most N triggered threads an hour per agent, so a noisy channel can't spend the budget.
4. **Scheduled posts by people** ("post this on Monday at 9") as a smaller part, or not at all.

## Where it came from

- Vercel board's watchers and scheduled messages; see [sources/vercel-board.md](../sources/vercel-board.md).
- scribe's digests in the collaboration plan (`mockups/cowork/collab-plan.html`).

## History

- 2026-12-03 · seed · written down from the comparison with Vercel board.
- 2026-12-14 · seed · fleshed out, with a prototype and its unknowns, in [automations](../automations/README.md).
