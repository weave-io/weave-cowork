# Apps, presence and notifications: CoWork everywhere a person is

**Status:** prototype · **Contexts:** Conversation, Agents, Identity, Voice, a new Notifications context (proposed) ·
**Updated:** 2026-12-14

**In one line:** CoWork as an app on the computer and the phone, with Web Push sent using the server's own keys. People
and agents have presence, people show typing, and there are notification rules per channel, thread and keyword, focus
time and quiet hours, and an email for what you missed. An ask for you always gets through focus.

Prototype: [`mockups/cowork/apps-and-notifications.html`](../../mockups/cowork/apps-and-notifications.html) (19 steps
with Play, free clicking, desktop and phone, dark and light). Research with sources: [`research.md`](research.md).
Screenshots: `docs/screens/ideas/apps-and-notifications/`.

This builds on [Knowing who's there](../knowing-whos-there/README.md) (stage 3 of the foundations roadmap) and fills in
its apps, rules, focus, email and the phone. Message delivery itself (the send queue, drafts, offline) stays with
[Messages that never get lost](../messages-never-lost/README.md). The contents of the inbox, direct messages and
reactions belong to the everyday-conversation prototype; calls belong to [Calls in threads](../calls-in-threads/README.md).

## Why

Today nothing reaches you outside an open CoWork tab. An agent that asks Rosa to run a command waits until she happens
to look, and nobody can tell whether she's at her desk, in a call or focusing. The only presence is who's in a voice
room and whether an agent's runner is connected. On a phone, CoWork is a web page in a browser tab.

What CoWork has today, as facts:

- Unread counts per channel and thread, from `ChannelRead`/`ThreadRead` on each person's stream (`UnreadProjection.cs`,
  `Api.Views.cs`, `Api.Threads.cs`), and the mentions inbox with requests (`/mentions`, `/requests`, `Mentions.vue`,
  the badge in `Sidebar.vue`).
- Live updates over SignalR. A connection is in a channel's group only if its person may see the channel
  (`Realtime.cs`, `AppHub` in `Hubs.cs`), and it catches up after a reconnect.
- Who's in a voice room, kept in memory (`VoicePresence` in `Voice.cs`). An agent's online dot comes from its runner's
  connection (`StatusDot.vue`), and its turns from `ActivityProjection.cs`.
- No web app manifest or service worker (`web/index.html` has only a favicon). Nothing uses the Notification API or
  Web Push. There's no presence for people, no typing, no rules, no focus, and no mail settings on the server.
- AGENTS.md sets two speed budgets (your own post within 100 ms, an agent visibly working within 1 s). Neither has a
  test.

## What it could look like

1. **Install.** The server menu has "Install the CoWork app": install it on this computer, or scan a code to put it
   on a phone. On iPhone it then needs Share › Add to Home Screen. Rosa turns notifications on, the browser asks once,
   and a test notification arrives. If the browser blocks them, an error explains how to allow them and offers Try
   again.
2. **Presence.** People are **active** or **away** (set automatically from their devices), **in a call**, or in
   **focus until 11:30** or **quiet hours until 08:00**. They can also choose **appear away**, and add a line of status
   text. Agents get presence from what they're doing; they never set it themselves:
   - **working on 2 threads** while a turn is open;
   - **waiting on Rosa** while an ask is open;
   - **asleep until mentioned** when a team agent has no running sandbox;
   - **offline** when a personal agent's runner has gone ("Sam's laptop is off").
3. **Typing.** "Sam is typing…" under the composer. Agents don't type: the live line already says what they're doing.
4. **Rules.**
   - **Always on:** asks and requests for you. These can't be turned off.
   - **A default:** every post; mentions, keywords and threads you follow (recommended); or only asks.
   - **Per channel:** all posts, mentions and asks, or nothing.
   - **Threads:** you follow the ones you start or reply in, and get one notification when a thread you started is
     done.
   - **Keywords**, and how much an agent's mention of you counts.
   - **Channels you can't see** never appear in the list, and nothing from them reaches you.
5. **Focus and quiet hours.**
   - **Focus** holds everything except asks and requests for you, and people you've marked as allowed to reach you.
     When it ends, one card lists what was held.
   - **Quiet hours** (19:00–08:00, all weekend) hold asks too. The thread tells whoever is waiting when the ask will
     reach Rosa.
6. **The phone.**
   - The ask lights up Rosa's lock screen. The push carries only an id. The phone wakes, fetches the words from the
     company's own server using her sign-in, and shows them.
   - Pressing the notification shows Deny and Open the ask. On iPhone, web notifications have no buttons, so a tap
     opens the app.
   - Open the ask goes straight to the card in the thread. She chooses Allow once, fixer works again, and the
     notification on her laptop clears itself.
   - A setting holds the phone's notifications until she has been away from the computer for 2 minutes. Asks go to
     every device at once.
7. **Someone without the right to answer.** Sam sees "fixer is waiting for Rosa", plus "Rosa is focusing until 11:30.
   Asks for her get through". At night he sees "It's Rosa's quiet hours: the ask reaches her at 08:00".
8. **Email.** After 8 hours without opening CoWork, one email arrives: asks waiting for you first, then mentions, then
   threads you started that are done, then busy channels. Asks are listed by name only. For a private channel it says
   "Open CoWork to read it", never the post's words.
9. **Speed budgets.** Each has a test that fails when it's slower:

   | What | Budget |
   |---|---|
   | Your own post on screen | 100 ms |
   | An agent visibly working | 1 s |
   | Typing seen by others | 300 ms |
   | A presence change seen by others | 2 s |
   | An ask accepted by the push service | 5 s |
   | Tap on a notification to the card on screen | 2 s |
   | A channel you've seen opens | 100 ms |

## How it fits CoWork

Following the event model in AGENTS.md:

- **Notifications are views.** Who should hear about a post, an ask or a finished thread is an automation. It reads a
  view built from Conversation's and Agents' events (`MessagePosted`, `PermissionRequested`, `ThreadResolved`) and a
  person's rules. It produces a **Notify** command for each person and device. Only what leaves CoWork is recorded as
  an event: `PushSent` (a push to a device) and `DigestSent` (an email). The in-app badge stays the existing unread
  view.
- **A person's choices are events on their own stream** (`person-{id}`), as `ChannelRead` already is. The proposed
  events are `DeviceAdded`/`DeviceRemoved`, `NotificationLevelSet` (per channel), `ThreadFollowed`, `KeywordAdded`,
  `FocusStarted`/`FocusEnded`, `QuietHoursSet` and `StatusTextSet`.
- **Presence and typing aren't events.** Like `VoicePresence`, they're kept in memory from connections and sent only to
  the connections that show that person. "Away" is worked out from the last activity on any of their devices.
  Agents' presence is a view of the task states (agreed 13 December 2026, `docs/architecture/event-model/mention-becomes-a-task.html, built`). Until
  tasks are built, it comes from the thread's working/waiting state.
- **Web Push needs no vendor.** The server makes a VAPID key pair (RFC 8292) and keeps it in the Data Protection key
  ring, as it keeps other secrets (#47). Each device's push subscription is stored, and payloads are encrypted
  (RFC 8291). The payload is only `{ n, kind }`; the service worker fetches `/api/notifications/{id}` with the sign-in
  cookie, and the server checks again that the person may still see it. No vendor's name goes into the server: the push
  service is whatever URL the browser gave.
- **Email** needs SMTP settings that an admin enters (any provider; no vendor named). The server sends nothing until
  they're set.
- **New context (proposed): Notifications.** It owns devices, rules, focus and quiet hours, the held queue, pushes and
  digests. It reads Conversation's and Agents' views through contracts, and never reaches into their tables.
  Presence could be part of it or part of Conversation; see Unknowns.
- **Architecture model.** A planned change in `docs/architecture/model/proposals/` comes once a direction is agreed:
  the Notifications context, the browser's service worker as a new part of the web client, and the browser's push
  service as an outside system.

## New words (proposed)

None of these are settled until the user agrees.

- **device:** one installed CoWork (a browser or the home-screen app) that can receive pushes for one person.
- **presence:** active, away, in a call, focus, quiet hours, appear away; and for an agent, working, waiting on someone,
  asleep until mentioned, offline. Not "status", which already means a thread's state.
- **status text:** the line a person writes beside their name ("Reviewing refunds"), which can expire.
- **focus:** a time-limited hold on notifications that asks still get through.
- **quiet hours:** a recurring hold that asks don't get through.
- **notification level:** what a channel tells you about: all posts, mentions and asks, or nothing.
- **follow** (a thread), **keyword**, **held** (waiting for focus or quiet hours to end), **digest** (the email).
- **gets through:** what reaches you despite focus or quiet hours.

## Unknowns

1. **How CoWork gets onto computers and phones.**
   - **Recommended:** an installable web app (PWA) everywhere, with Web Push from the server's own keys. It's small (a
     manifest, a service worker, keys in the key ring) and nothing sits between the server and the browser's push
     service. The costs: on iPhone it must be added to the home screen first, and its notifications show no buttons.
   - **Plus a desktop shell (Tauri):** start at login and a tray. This costs signing certificates for macOS and Windows,
     and a second way of updating beside "follows main".
   - **Native phone apps (Capacitor or similar):** lock-screen buttons on iPhone, critical alerts and calls that ring.
     This costs store accounts ($99 a year for Apple, $25 once for Google) and a push relay that Weave runs, holding the
     APNs/FCM keys. Every self-hosted server would depend on that relay, which is why Mattermost, Zulip and Rocket.Chat
     run one (research.md §6, §8).
2. **Answering an ask from the notification itself.**
   - **Recommended:** Deny from the notification. Allow only in the app, after unlocking, where the whole command and
     its reason show.
   - Allow and Deny both on the notification (desktop and Android): fastest, but you'd approve a command you haven't
     fully read.
   - Nothing on the notification: always open the app.
3. **Asks during quiet hours.**
   - **Recommended:** focus lets asks through; quiet hours hold them until morning, and the thread says when the ask will
     reach the person.
   - Asks always get through, day and night.
   - Asks wait, and after 30 minutes a project lead may answer instead. This would change "who answers", which was
     settled.
4. **What an agent's mention of you counts as.**
   - **Recommended:** the same as a person's mention in threads you follow; elsewhere it goes to the inbox without a
     push, because agents mention a lot.
   - Always the same as a person's mention.
5. **Where presence lives.**
   - **Recommended:** in the new Notifications context, together with focus and quiet hours, since they decide what's
     held.
   - In Conversation, with only the rules in Notifications.
6. **Can agents read presence?**
   - **Recommended:** an agent sees only what the waiting line says ("Rosa is focusing until 11:30"), through the ask's
     state, not a presence tool.
   - Give agents a `cowork_presence` tool, so they could choose whom to mention.
7. **Email.**
   - **Recommended:** a later slice, once an admin can enter SMTP settings.
   - Leave email out and rely on push alone.
8. **The budgets' numbers**, and how large the scratch server is that they're measured on.

## What it would take

Thin slices, in order:

1. **Install and asks on your devices.** Manifest, service worker, VAPID keys in the key ring, devices, and pushes for
   asks and requests only.
   - Demo: "Rosa installs CoWork on her phone, fixer asks, her phone lights up, she taps it and answers on the card."
   - Contexts: Notifications (new), Agents (asks), Identity (a device is a person's).
2. **Presence and typing.**
   - People: active and away from their devices, in a call from Voice, appear away, status text.
   - Agents: from the thread state, and from tasks once they're built.
   - Typing in channels and threads.
   - Demo: "Sam sees that Rosa is in a call and fixer is waiting on her, and sees Priya typing."
   - Contexts: Notifications or Conversation, Voice, Agents, Runners.
3. **Rules.** Levels per channel, following threads, keywords, an agent's mention, waiting for the computer to be idle
   before pushing to the phone, and the badge on the app icon (Badging API).
   - Demo: "Rosa mutes #random, keeps #checkout-app on all posts, and is told when 'refund' comes up."
4. **Focus and quiet hours**, with what gets through, the held summary, and the waiting line in threads.
   - Demo: "Rosa focuses until 11:30; Priya's mention waits, fixer's ask doesn't, and at 11:30 one card lists what was
     held."
5. **Email digest**, once an admin has entered SMTP settings.
   - Demo: "Rosa is off for a day and gets one email with the two asks at the top."
6. **Speed budget tests** in CI and the live checks, starting with the two in AGENTS.md. These can run alongside the
   other slices.
7. **Later, only if wanted:** a desktop shell; native phone apps with a relay.

What changes for existing data: nothing is rewritten. Every person starts on "mentions, keywords and threads I follow",
with no devices and no quiet hours. The existing unread and mentions views stay as they are.

## Where it came from

- The map of the whole product, area `clients` (`mockups/cowork/whole-product.html`, the "The Future" session, 14
  December 2026), and the landscape research (`ideas/sources/collaboration-landscape.md`, §15).
- Stage 3 of the foundations roadmap and [Knowing who's there](../knowing-whos-there/README.md).
- Research with links: [`research.md`](research.md). It covers:
  - Slack: rules, the mobile delay, pausing notifications;
  - Discord, and Teams' presence states and urgent messages;
  - Linear's inbox and mobile agents, and GitHub Mobile's deployment approvals;
  - Mattermost, Zulip and Matrix push relays;
  - Web Push RFCs 8030/8291/8292, and iOS web push with its missing action buttons;
  - Tauri and Capacitor, and how agent tools say "needs input".

## History

- 2026-12-14 · prototype · researched, with a clickable prototype and its unknowns, in Fleet session "CoWork: apps,
  presence and notifications (prototype)".
