# Everyday conversation: what a team needs to leave its chat app

**Status:** built · **Contexts:** Conversation, Agents, Projects, Runners, Identity · **Updated:** 2026-12-15

**In one line:** reactions, edits with history, pins, saved messages, reminders, scheduled messages, direct and group
messages, one Activity list, forum channels and statuses, each designed for a room where agents are members too.

The prototype is [`mockups/cowork/everyday-conversation.html`](../../mockups/cowork/everyday-conversation.html): sixteen
steps through Rosa's day, with Play, step buttons and free clicking. It has dark and light themes and desktop and phone
layouts. Screenshots are in [`docs/screens/ideas/everyday-conversation/`](../../docs/screens/ideas/everyday-conversation/).

## Why

CoWork has channels, threads, markdown posts, mentions, unread counts, a Mentions dialog, search, deleting and redacting,
and messages that are never lost (client ids). A team that wants to move its day off Slack or Discord expects more, and
expects it without thinking: reactions, editing a typo, pinning the release checklist, "remind me tomorrow", a DM.

These are the facts in the code today (14 December 2026):

- **No reactions, edits, pins, saved messages, reminders or scheduled sends.** `Api.Posts.cs` has post, delete
  (`MessageDeleted`), redact (`MessageRedacted`) and answer an ask. Nothing else changes a post.
- **No direct messages.** A channel is `text` or `voice` (`Api.Channels.cs`, `ChannelCreated.kind`), in a project or
  server-wide, private or not.
- **The only inbox is the Mentions dialog** (`web/src/components/modals/Mentions.vue`): mentions from
  `UnreadProjection`, plus the "Needs you" requests that `RefusalProjection` builds (#63). Asks live only as cards in
  their thread.
- **The composer is a plain textarea** with @-completion (`Composer.vue`). There are no files, no formatting help and
  no send-later option. The server already stores files for artifacts, content-addressed and up to 25 MB
  (`Artifacts.cs`).
- **Agents already say things without posting:** a thread's status dot (working / waiting / done), the private line,
  `cowork_resolve_thread`.

What changes when agents are members is what makes this more than a chat-app clone:

- **A reaction can be a signal.** Agents built for Slack already use 👀 for "on it" and ✅ for "done", and read people's
  reactions on their own messages ([Devin's Slack etiquette](https://devin.ai/blog/devins-slack-etiquette)). In CoWork,
  who answers for an agent is already known, so a ✅ can resolve a thread when the right person adds it, and only then.
- **An edit can arrive after the agent has started.** If an agent is already working on a message, it needs to hear
  about an edit, or it keeps working from the old text.
- **A DM with an agent is a thread with a harness session.** "One piece of work, one session" means each message you
  send it starts its own thread.
- **A reminder can be set by an agent** for the person who gave it the work ("merge this on Monday once CI is green").
- **Statuses matter for asks.** A personal agent's asks go only to its owner, so "on leave" changes what everyone waiting
  on that agent sees.

## What it could look like

The prototype's sixteen steps:

1. **Reactions.** Rosa mentions reviewer (Rosa's personal agent) in #checkout-app. Instead of posting "on it", reviewer
   reacts 👀, and a quiet line says it took the work.
2. **Edit while it works.** Rosa edits the message. "Tell reviewer about the change" is on by default: reviewer gets
   the new text as a reply marked as Rosa's edit, and answers that it has the change.
3. **Edit history.** "edited" opens every version, with what changed and whether the agent was told.
4. **✅ resolves.** Rosa reacts ✅ on reviewer's answer. Because Rosa answers for reviewer, the thread resolves, with
   Undo. Sam's ✅ is only a reaction.
5. **Pins and Later.** "Remind me about this" on Priya's post, with In an hour, Tomorrow, Monday and Custom. The header's
   pin button lists the channel's pins.
6. **A richer composer.** Formatting, and files: a file sent to an agent also goes into its workspace
   (`attachments/`).
7. **Send later.** Rosa schedules "@scribe summarise this week" for Friday 4 PM. The work starts when the message is
   sent. If scribe can't take it then, only Rosa is told (the private line, as built).
8. **A DM with your agent.** Each message to reviewer is its own thread. "Works in Checkout app" picks the project, which
   gives it repositories and a budget.
9. **A group DM with an agent.** Rosa, Sam and Sam's agent fixer. In direct messages, fixer takes work only from Sam,
   so Rosa's mention gets a private line and Sam gets a request. fixer's ask waits for Sam. "See it as Sam" shows Sam's
   side and the request in Sam's Activity.
10. **Who you can't DM.** The New message dialog greys out fixer and researcher with the reason. Choosing scribe (a team
    agent) asks which project it works in.
11. **An agent sets a reminder.** reviewer can't merge yet, so it sets Rosa a reminder for Monday 9 AM. Only Rosa sees
    the card (Keep, Change time, Cancel it). An agent may remind only whoever gave it the work.
12. **Activity.** One list replaces the Mentions dialog. Needs you comes first (an ask, a request, a reminder that's
    due), then Waiting on others, then mentions, replies, direct messages and reactions. Reactions never count in the
    badge.
13. **Later.** Saved, Reminders (your own and agents') and Scheduled. Only you see it.
14. **Forum channels.** #checkout-questions: one post per question, required tags, sorted by latest activity, each
    post's state (working, waiting, answered). scribe answers every new post first. Its asks go to whoever posted.
15. **A new forum post.** Posting without a tag is refused with a reason.
16. **Status.** "On leave until Mon 22 Dec", and what it means: reviewer's asks wait for Rosa, and anyone who mentions
    reviewer sees "waiting for Rosa, on leave until 22 Dec". An agent's status is what CoWork knows about it (working,
    waiting for someone, idle, no runner); agents don't set one.

**Left out on purpose:**

- **Zulip-style topics.** CoWork's threads already give every conversation its own name, and forum channels cover a
  channel made of named conversations.
- **Uploading custom emoji.** The picker shows Lumen Labs' own, but the admin screen for adding them comes later.
- **Presence, typing, push and the apps.** These belong to the "apps, presence and notifications" area.
- **Calls, documents and link cards.** These belong to the meetings, writing-together and connection-packages areas.
- **Polls, read receipts, translation and shared channels with other companies.**
- **Drafts that follow you, and the offline queue.** See [messages never lost](../messages-never-lost/README.md).

## How it fits CoWork

Mostly **Conversation**. Every piece is a command that produces an event in the stream it's about, plus views. The
places where it reaches other contexts are marked below.

| Piece | Command → event (stream) | View, automation |
|---|---|---|
| Reactions | React / Unreact → `ReactionAdded` / `ReactionRemoved` (`channel-` or `thread-`) | reactions on posts; Activity's reactions group |
| 👀 from an agent | Dispatcher, when an agent takes the work → `ReactionAdded` by the agent | replaces nothing; the thread line stays |
| ✅ and 🛑 signals | automation "a signal from whoever answers": reads a *signals* view (reactions on an agent's posts by whoever answers for it) → `ResolveThread` / `StopTurn` | **tension:** who answers is Agents' rule, and the reaction is Conversation's fact; the automation belongs in Agents, reading a Conversation view |
| Edits | Edit → `MessageEdited` (text, `toldAgents`) | edit history; automation "tell the agent about an edit" → a prompt to the harness session, like a reply |
| Pins | Pin / Unpin → `MessagePinned` / `MessageUnpinned` (channel) | pins per channel |
| Saved, reminders | Save, Remind → `MessageSaved`, `ReminderSet`, `ReminderDone`, `ReminderCancelled` (`person-{id}`) | Later; "due" is computed from the clock in the Activity view, so a due reminder is not an event (notifications are views) |
| Agent-set reminders | a CoWork tool `cowork_remind` → `ReminderSet` with `setBy` the agent, on the person's stream | refused unless the person gave the agent the task (**Agents** decides, from the task) |
| Scheduled messages | Schedule → `MessageScheduled` (`person-{id}`) | automation "send what's due" reads the due list and sends the ordinary Post command as the author, with its client id, so it can't post twice |
| Direct and group messages | a channel of a new kind, `direct`, with no project; its members are fixed at the start (add someone → a new group, as Slack does) | the sidebar's Direct messages; Access stays "members see it" |
| A DM with an agent | each top-level message to an agent is the same as a mention: it gives the agent a task, and that opens a thread | **Agents:** a personal agent's grant gets "in direct messages: only me / also these people"; **Projects:** "works in" a project the sender belongs to, for repositories and the budget |
| Activity | no new events; a view over mentions, replies, asks (Agents), requests (`RefusalProjection`), reminders, DMs and reactions | replaces the Mentions dialog |
| Forum channels | `ChannelCreated` with `kind: "forum"`; a post needs at least one tag (`ForumPostTagged`) | the forum list, sorted by the last event in each post's thread; "answered first by" an agent is a task given on every new post (**tension:** this is [agents that start themselves](../agents-that-start-themselves/README.md)) |
| Files | Post with files → the server keeps the bytes in the store artifacts already use (25 MB) | when an agent is in the thread, its runner copies the file into the workspace (**Runners**, through the existing upload path in reverse) |
| Status | SetStatus / ClearStatus → `StatusSet` / `StatusCleared` (`person-{id}`) | member list, mention completion, "waiting for Rosa, on leave until …" |

- **Nothing vendor-specific.** Signals, reminders and files go through CoWork's own tools and the runner's adapter.
- **Stored names stay.** Existing posts and channels keep their events. `MessageRedacted` must also redact the words in
  `MessageEdited` events once edits exist.
- **The architecture changes:** Conversation gains parts (reactions, edits, the Later and Activity views, a scheduler
  automation and the forum kind), Agents gains the signal automation and reminder rights, and the runner gains a file
  download. A planned change in `docs/architecture/model/proposals/` comes once the user agrees a direction.

## New words

All of these are proposals until the user agrees:

- **reaction** (Conversation): an emoji a member adds to a post.
- **signal** (Agents): a reaction an agent acts on: 👀 (taking it), ✅ (resolve), 🛑 (stop its turn).
- **direct message** and **group message** (Conversation): a conversation between members that isn't a channel. This
  avoids "DM channel".
- **edit history** (Conversation).
- **pin** (Conversation): per channel.
- **Later** (Conversation): one person's saved messages, reminders and scheduled messages.
- **reminder** (Conversation): a time to bring a post back to one person, set by them or by an agent they gave work to.
  Not a **request**, which is a fix only a person can make.
- **scheduled message** (Conversation).
- **Activity** (Conversation): the one list that replaces Mentions.
- **forum channel** and **tag** (Conversation). A tag is a forum's own label; see unknown 12.
- **status** (Identity): what a person says about themselves. For an agent, CoWork shows what it knows.

## Unknowns

**Decided 15 December 2026:** the user said "build it", which takes every recommendation below. The decisions are
listed in the build brief, [docs/build/everyday-conversation.md](../../docs/build/everyday-conversation.md), with the
planned change `everydayConversation` and its board.

Each with options, what each costs, and a recommendation.

1. **Which reactions mean something to agents?**
   - **(A) 👀, ✅ and 🛑 only (recommended).** Small, easy to explain, and the emoji picker says what each does.
   - (B) Also 👍 and 👎 on an agent's message, sent to its harness session as feedback, as Devin does. This puts a
     prompt into a session without anyone writing one, which pushes against "agents pull context".
   - (C) None. Reactions are only social, and agents resolve threads with their tool.
2. **Who resolves or stops with a signal?**
   - **(A) Whoever answers for the agent, plus whoever started the thread (recommended).** This is the same rule as
     asks.
   - (B) Anyone in the channel. Cheaper to explain, but Sam could resolve Rosa's work.
3. **An edit while the agent works.**
   - **(A) A "Tell the agent" box, on by default (recommended).**
   - (B) Always tell it.
   - (C) Never tell it; the agent can read edits with a tool.

   Either way, removing a mention in an edit never stops the agent: 🛑 or a reply does that.
4. **Who sees edit history?**
   - **(A) Everyone who can see the message (recommended).** The events keep every version anyway, so hiding them would
     be pretend privacy. This is Zulip's default.
   - (B) Only the author, as Mattermost does.
5. **A DM with an agent: a thread per message, or one long session?**
   - **(A) A thread per message (recommended).** This follows rule 2: small contexts, and threads that run side by side.
   - (B) One session per DM. Feels like ChatGPT, but the context grows without end and can't run in parallel.
6. **Where a DM with an agent works.**
   - **(A) A personal agent works in its agent folder unless you pick a project; a team agent must have a project you
     belong to, for its repositories and budget (recommended).**
   - (B) No DMs with team agents in the first version.
7. **A personal agent in someone else's DM.**
   - **(A) In direct messages it takes work only from its owner, and the owner can let others in, per conversation,
     from a request (recommended).** This reuses the private line and request built in #63.
   - (B) It follows its project grant, which a DM has no project to apply.
8. **Who can read a DM with an agent.**
   - **(A) Say plainly that a personal agent's owner can read its threads, because they run on the owner's machine, and
     that admins can't read DMs in the app (recommended).** Compliance export comes with the enterprise area.
   - (B) Hide the owner's access. That isn't possible: the harness's data is on the owner's machine.
9. **Agent-set reminders.**
   - **(A) Only for whoever gave the agent the task (recommended).**
   - (B) For anyone in the thread.
   - (C) None, leaving it to [agents that start themselves](../agents-that-start-themselves/README.md).
10. **A scheduled message when the time comes.**
    - **(A) It is sent as the author, as if typed then. If the author has lost access to the channel, it isn't sent and
      the author is told in Activity (recommended).**
    - (B) It is sent anyway, which leaks access.
11. **Activity: a page or a dialog?**
    - **(A) A page in the sidebar that replaces the Mentions dialog (recommended).** A to-do list needs room.
    - (B) Keep the dialog and grow it.
12. **Forum tags or thread labels?**
    - **(A) Build forum tags as labels (`tag=refunds`) from the [thread states and labels](../thread-states-and-labels/README.md)
      idea, so filtering and agents waiting on them work the same way (recommended).** That makes labels come first.
    - (B) Tags of their own now, merged later.
13. **An agent that answers every forum post first.**
    - **(A) A forum setting, "answered first by", which gives the agent a task on each new post, with asks going to the
      poster (recommended).** This needs tasks (agreed 13 December, not built).
    - (B) Leave it out until agents can start themselves.
14. **Files.**
    - **(A) The server keeps them in the store artifacts use (25 MB each), and the runner copies them into the workspace
      when an agent is in the thread (recommended).**
    - (B) Links only, with no uploads. Cheaper, but nobody expects that.
15. **Status and a personal agent's asks.**
    - **(A) The asks wait, and everyone waiting sees why and until when (recommended).** Nothing new decides for the
      owner.
    - (B) They go to a stand-in the owner names. Useful, but it is delegation, a bigger rule.
16. **Where DMs sit.**
    - **(A) A "Direct messages" group at the bottom of the sidebar, as Slack does (recommended).**
    - (B) A separate home with its own list, as Discord does. That needs one more rail button and moves people between
      two places.

## What it would take

Thin slices, in order. Each has a demo sentence.

1. **Reactions, and agents' 👀.** "Rosa reacts 🎉 to Sam's post, Sam sees it at once, and reviewer's 👀 shows it took
   Rosa's message." Conversation, plus Agents (Dispatcher adds the 👀).
2. **✅ and 🛑 signals.** "Rosa's ✅ on reviewer's answer resolves the thread; Sam's doesn't." Conversation and Agents.
3. **Edits with history, and telling the agent.** "Rosa fixes a typo and adds a rule; reviewer gets the change and
   says so." Conversation and Agents (prompt).
4. **Activity.** "Rosa sees the ask from reviewer, Sam's request and Priya's mention in one list, asks first."
   Conversation, reading Agents' asks.
5. **Saved, pins and your own reminders (Later).** "Rosa saves Priya's question and is reminded at 11." Conversation,
   with a clock in the Activity view.
6. **Direct and group messages with people.** "Rosa DMs Sam; nobody else sees it." Conversation and Identity.
7. **DMs with agents.** "Each message Rosa sends reviewer is its own thread in Checkout app; Rosa's mention of fixer
   asks Sam." Conversation, Agents, Projects and Runners.
8. **Scheduled messages.** "Rosa's Friday message to scribe goes out at 4 PM, and scribe starts then." Conversation
   (scheduler automation).
9. **Reminders from agents.** "reviewer sets Rosa a reminder for Monday; Rosa cancels it." Agents (`cowork_remind`)
   and Conversation.
10. **A richer composer and files.** "Rosa drops a CSV on reviewer and it's in the workspace." Conversation, Runners
    and Artifacts' store.
11. **Forum channels.** "Priya posts a question with a tag; it sorts to the top, and scribe answers first." Conversation,
    plus Agents once tasks are built.
12. **Status, and custom emoji.** "Rosa's 'on leave' shows wherever someone waits on reviewer." Identity and
    Conversation.

No new bounded context is needed.

## Where it came from

- The whole-product map, `mockups/cowork/whole-product.html` (area "Everyday conversation"), and the collaboration
  landscape research (`ideas/sources/collaboration-landscape.md` in the same worktree).
- Slack: the [Activity view](https://slack.com/help/articles/19693583638803-Triage-notifications-in-the-Activity-tab)
  (mentions, threads, reactions, filters; reactions never badge),
  [saved for later and reminders](https://slack.com/help/articles/360042650274-Save-messages-and-files-for-later)
  (Later, since late 2026 split into To-dos and Saved),
  [send, schedule and draft](https://slack.com/help/articles/201457107-Send-and-read-messages).
- Discord: [forum channels](https://support.discord.com/hc/en-us/articles/6208479917079-Forum-Channels-FAQ) (required
  tags, list or gallery, sort by activity).
- Zulip: [topics](https://zulip.com/help/introduction-to-topics) and
  [edit history](https://zulip.com/help/view-a-messages-edit-history), visible to everyone by default, with an admin
  setting to restrict it.
- Mattermost: [edit history visible only to the author](https://docs.mattermost.com/end-user-guide/collaborate/send-messages.html).
- Agents and reactions: [Devin's Slack etiquette](https://devin.ai/blog/devins-slack-etiquette) (👀 on it, ✅ landed,
  people's reactions sent to the session), [Devin in Slack](https://docs.devin.ai/integrations/slack).
- CoWork's code: `Api.Posts.cs`, `Api.Channels.cs`, `Dispatcher.cs`, `UnreadProjection.cs`, `RefusalProjection.cs`,
  `Artifacts.cs`, `web/src/components/Composer.vue`, `PostItem.vue`, `modals/Mentions.vue`.
- Related ideas: [messages never lost](../messages-never-lost/README.md), [thread states and
  labels](../thread-states-and-labels/README.md), [a mention that can't reach](../mentions-that-cant-reach/README.md),
  [agents that start themselves](../agents-that-start-themselves/README.md), [tasks](../tasks/README.md).

## History

- 2026-12-14 · prototype · researched, prototyped and put to the user by the "Everyday conversation" session of "The
  Future".
- 2026-12-15 · agreed · the user said "build it": every recommendation. Being built in 12 slices.
- 2026-12-15 · built · all twelve slices: #160 (reactions), #162 (signals), #165 (edits), #169 (Activity), #170 (Later and
  pins), #172 (direct messages), #175 (direct messages with agents), #177 (scheduled messages), #178 (reminders from agents),
  #179 (files), #182 (forums), #184 (status), and custom emoji with this record.
