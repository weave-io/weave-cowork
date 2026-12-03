# Knowing who's there

**Status:** prototype · **Contexts:** Conversation, Voice · **Updated:** 2026-12-03

**In one line:** push notifications, presence, what agents are doing, typing indicators, and speed budgets with tests
that fail when the app gets slower.

## Why

Nothing reaches you outside the open tab, and the only presence is who's in a voice room. You can't tell whether an
agent heard you until it answers.

## What it could look like

- **Push:** Web Push with the server's own keys, so no third party sees anything. The payload carries only an id; the
  app fetches the message when it wakes. Asks for you always come through; everything else follows your settings and
  focus time. iPhones get it for CoWork added to the home screen.
- **Presence:** active, away, in a call, focus until a time, sent only for the people on your screen.
- **Agents:** "working on 1 thread", "asleep until mentioned".
- **Typing** in channels and threads.
- **Speed budgets**, each with a test that fails when slower: your message appears in under 50 ms, a channel you've
  seen opens in under 100 ms, an agent shows it heard you in under 1 s, search as you type in under 150 ms, joining
  a call in under 2 s.

## How it fits CoWork

- **Conversation** owns presence and notifications; agents' activity comes from **Runners** through their events.
- Native apps later go through a small push relay or UnifiedPush.
- Overlaps [thread states and labels](../thread-states-and-labels/README.md): "an agent shows it heard you" is the
  thread's first state.

## Unknowns

1. **Push for native apps:** a relay we run, UnifiedPush, or web only for now (recommended).
2. **The budgets' numbers**, and the size of the scratch server they're measured on.

## Where it came from

- The foundations plan, "A chat you can trust" (`mockups/cowork/foundations-plan.html`), and its prototype
  (`mockups/cowork/foundations.html`). Stage 3 of `mockups/cowork/foundations-roadmap.html`.

## History

- 2026-11-29 · prototype · in the foundations plan and prototype.
- 2026-12-03 · moved here. Stage 3 of the roadmap.
