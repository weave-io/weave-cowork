# Calls and meetings: talk live in any thread, with agents in the room

**Status:** prototype · **Contexts:** Voice, Conversation, Agents, Runners, Sandboxing (the gateway), Hosting ·
**Updated:** 2026-12-14

**In one line:** a call in any thread or DM in one click, with camera, screen share and drawing; agents in the call that
answer by name and act only on a button; scheduled meetings with an agenda thread; notes with times, and decisions and
follow-ups filed afterwards for the people who missed it; and a call server the installer runs itself.

Prototype: [`mockups/cowork/calls-and-meetings.html`](../../mockups/cowork/calls-and-meetings.html) (20 steps, Play or
click around; "You are" switches between Rosa, Sam and Alex). Screenshots: `docs/screens/ideas/calls-and-meetings/`.
Research with links: [`research.md`](research.md).

This builds on [Calls and screens in any thread](../calls-in-threads/README.md) (the call screen in
`mockups/cowork/foundations.html`, step 3) and adds what that didn't cover: meetings, notes, filing, people who missed
it, the hard cases and the installer.

## Why

Today CoWork has voice channels and nothing else: a call can't happen where the work is, nobody can share a screen, an
agent can't hear what was decided, and nothing said in a call is kept. The single-host installer doesn't run the call
server, so voice looks like it depends on an outside service (the user asked why on 27 November and 14 December).

## What CoWork has today

- Voice channels on LiveKit: the server signs one-hour room tokens by hand (`src/CoWork.Server/Voice.cs`,
  `Api.Voice.cs`, rooms named `channel-{id}`); the web app loads `livekit-client` on first join (`web/src/voice.ts`,
  `web/src/components/VoiceRoom.vue`).
- Who's in a room is what browsers report over the hub, in memory (`VoicePresence`): no events and no history.
- `deploy/docker-compose.yml` runs LiveKit 1.13.11 under the `voice` profile; `deploy/single-host/cowork-host.sh voice`
  only stores an outside URL, key and secret.

## What it could look like

1. Sam presses **Call** in the thread "Refund comes out a cent high". The call docks above the thread; the sidebar shows
   who's in it under the thread; Rosa and Priya join with one click.
2. Sam **brings in reviewer**. It listens. Rosa asks "reviewer, what does the fix do?" and it answers aloud; the turn
   reaches its harness session marked as spoken, and the answer is posted in the thread.
3. "reviewer, add that order as a test" is **heard, not done**: a button appears for anyone in the call. Rosa presses
   it, which posts a typed request from Rosa. reviewer asks to run `bun test`; Sam started the thread, so the ask goes to
   Sam and everyone else sees "waiting for Sam".
4. Sam shares staging, Rosa circles the wrong cent (strokes fade unless pinned), and Priya shows **reviewer's sandbox
   browser** as one more screen, view only.
5. Rosa presses **Record**. Everyone sees it; Alex, joining late, is told before his microphone opens.
6. Rosa **schedules a meeting** from #checkout-app for Thursday: people, an agenda, scribe to take notes, reviewer to
   listen, researcher to prepare a brief. The meeting is an **agenda thread** from that moment: Sam adds an item and
   says he can't come; researcher's brief arrives before anyone joins.
7. In the meeting the agenda runs on the side and scribe keeps **notes** with times. Alex arrives late and presses
   **Catch me up**: a summary only he sees. Rosa marks a decision; scribe hears "Priya will check five orders" and drafts
   a follow-up.
8. Afterwards scribe posts the notes: in short, decisions, follow-ups, times per agenda item. They're a draft until
   someone who was there presses **File**: reviewer's follow-up becomes a task in a new thread, Priya's and Sam's go to
   their inboxes.
9. Sam, who missed it, sees in his inbox what was decided, what's his, and the two minutes about his item.
10. The hard cases: no call server (people see why, the admin sees how), someone outside the project opening the link
    (a request to the lead instead), a personal agent whose machine is off, a network that blocks UDP (the relay), an
    encrypted call (no agents, captions, notes or recording), agents answering each other (stop after 3 turns), nobody
    came, a three-hour call (chapters).
11. Server settings → Calls: the call server runs on this machine, started by the installer, with its ports checked;
    another call server is still an option.

## How it fits CoWork

- **Voice** (perhaps renamed **Calls**) owns calls, meetings, recordings, captions and notes. A call gets its own
  stream, linked to the thread it's in. LiveKit's webhooks come in as commands (`PersonJoinedCall`, `PersonLeftCall`),
  checked against LiveKit's room list because webhooks can be lost. That replaces the in-memory `VoicePresence` (a
  tension today).
- **Conversation** gets the call post, the agenda thread and the notes post. **Agents**: bringing an agent in, a
  heard request turned into a typed one, and filing a follow-up as "give work" (needs tasks from mentions,
  `docs/architecture/event-model/mention-becomes-a-task.html, built`).
- **A call bridge** next to the server (a LiveKit Agents worker) brings agents into calls: speech to text and back
  through the **model gateway**, so neither the server nor a sandbox holds a speech vendor's key, and the harness never
  touches audio. Its turns go to the agent's harness session through the runner as today. A sandbox's browser frames
  go over the runner's existing connection; the sandbox gets no network.
- **Hosting**: the installer runs LiveKit (and, only when recording is on, its recorder and a Redis).
- No vendor in the server: "call server" is a contract (room tokens, webhooks, a recorder); LiveKit is the first kind.
  Speech goes through the gateway as a model capability.
- Event sketch: `CallStarted`, `PersonJoinedCall`, `PersonLeftCall`, `CallEnded`, `NotesTurnedOn`, `RecordingStarted`,
  `RecordingStopped`, `AgentBroughtIn`, `MeetingScheduled`, `AgendaItemAdded`, `DecisionMarked`, `FollowUpDrafted`,
  `NotesFiled`. Automations: whenever a call with notes ends, scribe drafts them; whenever an agent's follow-up is
  filed, give work; whenever a meeting is 5 minutes away, its people see a reminder (a view).
- What changes for existing data: nothing migrates. Voice channels keep their rooms (`channel-{id}`); calls in threads
  are new streams. Presence history starts from the first call after the change.
- Architecture: once a direction is agreed, a planned change in `docs/architecture/model/proposals/` (the call bridge,
  the call server contract, the gateway's speech capability) and a board in `docs/architecture/event-model/`.

## New words

Proposed, none settled:

- **meeting**: a call planned ahead, with a time, people, agents and an agenda thread. A **call** stays any live talk
  in a thread, DM or voice channel.
- **agenda thread**: the thread a meeting gets when it's scheduled.
- **notes**: what scribe writes from what's said, with times; a draft until filed.
- **follow-up**: something someone said they'd do, drafted in notes; filed, it becomes a task (an agent's) or an inbox
  item (a person's).
- **recording** and **captions**: what's kept when someone presses Record; the live text of what's said.
- **call bridge**: the process that brings agents into calls.
- **call server**: what carries a call's media (LiveKit today).

## Unknowns

1. **The installer runs the call server?** (asked 27 Nov and 14 Dec)
   - Run LiveKit next to CoWork like Dex: one more unit, generated key, pinned image updated with CoWork, port checks;
     relay (TURN) on 3478/udp and 5349/tls by default, since TURN on 443 needs its own name and address. About 2–3
     days. **Recommended.**
   - Also browser-to-browser for 2–3 people: a second code path, still needs a relay for some networks, and no agents,
     captions or recording.
   - Keep "bring your own" only: no work, the dependency stays (kept anyway as "Use another call server").
2. **Where calls happen:** any thread, any DM (with the Conversation area's DMs), and voice channels stay
   (**recommended**); or video added to voice channels only.
3. **Agents in a call:** brought in by a person, answers aloud and short with the full answer in the thread, acts only on
   a typed request or a button (**recommended**); text-only answers (cheaper, less natural); acting on spoken requests
   after a spoken yes (not recommended).
4. **Speech to text:** through the gateway, with "on this machine" (a small Whisper model, ~2–4 s behind on CPU) as a
   provider the installer runs (**recommended**); or only a model provider (better, costs per minute, audio leaves).
5. **Keeping what's said:** two announced switches, Notes and Record, anyone in the call may press them, kept 30 days
   (notes with the thread) (**recommended**); one Record switch for both; or only the organiser or a lead.
6. **How a recording is made:** each person's audio and each screen as its own file, lined up by the player (light;
   needs LiveKit's recorder and Redis) (**recommended**); one mixed video (a headless browser, ~4 CPUs per call);
   audio only.
7. **From notes to work:** scribe drafts and anyone who was there files (**recommended**); or scribe files on its own.
8. **Scheduling:** CoWork's own meetings with an agenda thread and reminders, an invite file by email once the server
   sends email (**recommended**); calendar sync through a connection later.
9. **Encrypted calls:** a per-call choice that turns off agents, captions, notes and recording, and says so
   (**recommended**); or give agents the key.
10. **An agent's browser in a call:** frames over the runner's connection, shown by the call bridge (**recommended**); or
    the sandbox joins the call server itself (opens its network).

## What it would take

| # | Slice | Demo sentence | Contexts |
|---|-------|---------------|----------|
| 1 | The installer runs the call server | Alex installs CoWork on a fresh machine and talks in #checkout-standup with nothing else set up. | Hosting, Voice |
| 2 | Calls in any thread, as events | Sam presses Call in the rounding thread, Rosa joins from the sidebar, and afterwards the thread says "18 min · Sam, Rosa". | Voice, Conversation |
| 3 | Camera, screen share, drawing | Sam shares staging and Rosa circles the wrong cent. | Voice |
| 4 | Captions and Notes through the gateway | Rosa turns on Notes; everyone sees the banner and captions within 2 s. | Voice, Sandboxing, Hosting |
| 5 | Agents in a call | Rosa says "reviewer, what does the fix do?" and hears the answer; "add it as a test" becomes a button. | Voice, Agents, Runners |
| 6 | Recording | Rosa presses Record; Alex, joining late, is told first; the thread has the recording afterwards. | Voice, Hosting |
| 7 | Meetings with an agenda thread | Rosa schedules Thursday's review; researcher's brief is in the thread before it starts. | Voice, Conversation, Agents |
| 8 | Notes become decisions and follow-ups | Rosa files the notes; reviewer's follow-up is a working task and Sam's is in his inbox. | Voice, Agents |
| 9 | An agent's browser in the call | Priya presses "reviewer's browser" and everyone sees the branch's refund page. | Runners, Voice |

Slice 8 needs tasks from mentions. DMs come with the Conversation area's prototype; people's to-dos may become issues
once the Work tracking prototype is decided.

## Where it came from

- The user: video calling and screen sharing (29 November 2026), "jump in voice channels, interact" (14 December 2026),
  and why voice needs a separate service (27 November and 14 December 2026).
- The whole-product map's "Calls and meetings" area (the session "The Future", 14 December 2026).
- [Calls and screens in any thread](../calls-in-threads/README.md); stage 4 of `mockups/cowork/foundations-roadmap.html`.
- Slack huddles and AI huddle notes, Teams Facilitator and recap, Zoom AI Companion, Google Meet's "Take notes for me",
  Discord voice, stage and scheduled events, LiveKit's self-hosting, recording, Agents and encryption docs: links in
  [`research.md`](research.md).

## History

- 2026-12-14 · prototype · clickable prototype, research and unknowns, building on calls-in-threads.
