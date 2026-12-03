# Messages that never get lost

**Status:** prototype · **Contexts:** Conversation · **Updated:** 2026-12-03

**In one line:** nothing anyone writes is ever lost, and the app always says what state a message is in: sending,
waiting to send, or didn't send with Try again.

## Why

Today the composer clears and then posts. If the post fails, the text is gone and nothing says so, and a retry could
post twice. Nothing works without a connection.

## What it could look like

1. Rosa sends with the network off. The message shows at once as "Waiting to send", and goes in order once Rosa is back online.
2. A server error shows "Didn't send · Try again", with the text still there.
3. Sending twice never posts twice.
4. Drafts are kept per channel and thread, and follow you between devices.
5. On reconnect, a quiet "Reconnecting…" bar, then "Caught up on 3 messages".

## How it fits CoWork

- Each message gets an id in the browser (as Discord's nonce and Matrix's transaction id do); the server treats a
  second post with the same id as the same post. A send queue in the browser's storage.
- Catching up after a reconnect is already built.
- The same id would make posts from the [CLI](../your-own-harness/README.md) and from
  [CI](../ci-and-deployments-post/README.md) safe to retry, as Vercel board's idempotent posts are.

## Unknowns

Decision 5 of the foundations plan:

1. **Reliability first.** Fix sending and add push notifications before any new feature (recommended), or alongside.

## Where it came from

- The foundations plan, "A chat you can trust" (`mockups/cowork/foundations-plan.html`), and its prototype screen
  "When the network drops" (`mockups/cowork/foundations.html`). Stage 2 of `mockups/cowork/foundations-roadmap.html`.
- The bug itself (a failed send loses your text) is being fixed now, on its own, as item F of the plan of action.

## History

- 2026-11-29 · prototype · in the foundations plan and prototype.
- 2026-12-03 · moved here. Stage 2 of the roadmap; the lost-message bug is item F, in progress.
