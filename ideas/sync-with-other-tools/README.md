# Threads that sync with GitHub, Slack and Linear

**Status:** seed · **Contexts:** Conversation, Identity · **Updated:** 2026-12-03

**In one line:** a channel can be linked to a GitHub repository, a Slack channel or a Linear team, so issues, pull
requests and conversations there become CoWork threads, replies reach both sides, and a pull request's state shows on
its thread as labels agents can wait on.

## Why

People already review in GitHub and talk in Slack. An agent shouldn't need everyone to come to CoWork for each reply,
and an agent waiting for a review shouldn't poll GitHub.

## What it could look like

1. A lead links #checkout-app to the repository `lumen/checkout-app`. Each new issue and pull request becomes a thread;
   its comments and reviews become replies.
2. A pull request's thread carries labels: `pr=open`, `review=approved`, `head=3f9a1c2`. The reviewer agent waits for
   `review=approved` (see [thread states and labels](../thread-states-and-labels/README.md)).
3. Nothing goes back to GitHub unless the link says so, since a repository may be public. With it on, an agent's reply
   in the thread becomes a comment on the pull request.
4. Later, a Slack channel linked to a CoWork channel: replies flow both ways, and Slack users show as "Sam via
   Slack".

## How it fits CoWork

- **Each platform sits behind a contract.** AGENTS.md says a vendor's name never goes into the server, the web app
  or the contracts. So sync is a separate process that speaks a sync protocol, the way a pool speaks the pool
  protocol, with a check suite.
- **Credentials** for the platform stay with that process or CoWork's connection store, never in a sandbox.
- **Identity:** a Slack or GitHub user is neither a person of this server nor an agent, so they're not a member. They
  need a word of their own, and they can never answer an agent's ask.

## New words

- **link** or **synced channel** (proposed): a channel tied to a place on another platform.
- **outside author** (proposed): someone who writes through a sync and isn't a member.
- **sync protocol** (proposed).

## Unknowns

1. **Which platform first?** GitHub (recommended: agents' own pull requests are the first thing to wait on), Slack,
   or Linear.
2. **In only, or both ways?** In only first (recommended), then out per link.
3. **What an outside author may do.** Their replies reach the agent's harness session as messages marked as outside,
   or are kept out of its context, as Devin does for people without access.
4. **Slack's code channels.** Mirroring CoWork threads into Slack Code later, through its API, or not at all.

## Where it came from

- Vercel board's sync with Slack, GitHub and Linear (`packages/board/docs/02-sync/`); see
  [sources/vercel-board.md](../sources/vercel-board.md).
- "Slack Code's API could be a way in later", in the collaboration plan (`mockups/cowork/collab-plan.html`).

## History

- 2026-12-03 · seed · written down from the comparison with Vercel board.
