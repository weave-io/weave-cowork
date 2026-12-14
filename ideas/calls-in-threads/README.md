# Calls and screens in any thread

**Status:** prototype · **Contexts:** Voice, Agents · **Updated:** 2026-12-03

**In one line:** a call in any thread, with camera and screen sharing, pointers and drawing; agents that listen and
answer by name; an agent that shares the browser in its sandbox; and notes from scribe afterwards.

## Why

Calls belong where the work is. Today voice is only in voice channels.

## What it could look like

1. Every thread has a Call button that opens a room named after it. Afterwards the thread shows who joined and for how
   long. Voice channels stay for drop-in rooms like a standup.
2. Anyone shares a screen or a window, with audio. Others get a pointer with their name and can draw on it when the
   sharer allows; strokes fade unless pinned.
3. An agent in the thread joins as a participant. It listens, answers when someone says its name, and acts only on a
   typed request or a button. Its turn goes to its harness session, marked as spoken.
4. An agent shares the headless browser in its sandbox as a video track. The sandbox's network stays locked: frames go
   over the runner's existing connection. Taking control would be an ask, later.
5. After the call: a recording only if someone pressed Record (everyone sees a banner), captions, and notes from
   scribe with times that open the recording there.

## How it fits CoWork

- **Voice** already runs on LiveKit, which CoWork signs tokens for; video and screens are more tracks in the same room.
- Agents in calls run as a LiveKit Agents worker next to the server; speech goes to text through the gateway.
- End-to-end encryption as a per-call choice turns agents, captions and recording off, and the call says so.
- Remote control needs a native helper, so it waits.

## Unknowns

Decision 4 of the foundations plan:

1. **Calls.** Calls in any thread with all of the above (recommended), or video in voice channels only, no agents in
   calls.

## Where it came from

- The foundations plan, "Calls and screens" (`mockups/cowork/foundations-plan.html`), and its prototype screen
  "A call in a thread" (`mockups/cowork/foundations.html`). Stage 4 of `mockups/cowork/foundations-roadmap.html`.

## History

- 2026-11-29 · prototype · in the foundations plan and prototype.
- 2026-12-03 · moved here. Stage 4 of the roadmap.
- 2026-12-14 · prototype · built on by [Calls and meetings](../calls-and-meetings/README.md): meetings, notes, filing, the installer.
