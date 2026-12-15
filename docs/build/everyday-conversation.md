# Build brief: everyday conversation

[ideas/everyday-conversation](../../ideas/everyday-conversation/README.md), which the user told us to build on 15 December
2026 ("build it"). That takes every recommendation in the idea's unknowns, listed below.

- **Prototype:** [mockups/cowork/everyday-conversation.html](../../mockups/cowork/everyday-conversation.html). Build what
  it shows, and nothing more.
- **Planned change:** `everydayConversation` in
  [docs/architecture/model/proposals/everyday-conversation.c4](../architecture/model/proposals/everyday-conversation.c4).
  Each slice applies its part.
- **Event-model board:**
  [docs/architecture/event-model/everyday-conversation.html](../architecture/event-model/everyday-conversation.html).

**The demo sentence:** Rosa reacts ✅ on reviewer's answer in #checkout-app and the thread resolves. Rosa fixes a message
reviewer is working on and reviewer is told. Rosa saves Priya's question and is reminded at 11, schedules a message to
scribe for Friday, and sends reviewer a direct message that becomes its own thread. Everything that needs Rosa is in
Activity.

## The decisions (15 December 2026)

1. **Three signals.** 👀 means an agent took the work; agents add it when work is given to them. ✅ resolves the thread
   and 🛑 stops the agent's turn. 👍 and 👎 are not sent to the session.
2. **Who a signal counts from.** ✅ counts from whoever answers for the agent, or whoever started the thread. 🛑 counts
   only from whoever answers for the agent. Anyone else's ✅ is a reaction.
3. **Edits while the agent works.** A "Tell the agent" box, on by default, sends the new text to the agents working in
   the thread. Removing a mention doesn't stop an agent.
4. **Edit history.** Everyone who can see the message can see its history. Redacting a message also redacts its edits.
5. **A DM with an agent is a thread per message.**
6. **Where a DM with an agent works.** A personal agent works in its agent folder unless you pick a project you belong
   to. A team agent needs a project you belong to.
7. **A personal agent in someone else's DM** takes work only from its owner. The owner can let others in, per
   conversation, from a request.
8. **Who can read a DM with an agent.** The screen says that a personal agent's owner can read its threads. Admins can't
   read DMs in the app.
9. **Agent-set reminders** are only for whoever gave the agent the work in that thread.
10. **A scheduled message** is sent as its author when it's due. If the author can no longer see the channel, it isn't
    sent and the author is told in Activity.
11. **Activity** is a page in the sidebar that replaces the Mentions dialog.
12. **Forum tags are labels** on the post's thread (`tag=refunds`), the first labels from the
    [thread states and labels](../../ideas/thread-states-and-labels/README.md) idea.
13. **"Answered first by"** is a forum setting: the agent gets each new post as if it had been mentioned, and its asks go
    to whoever posted.
14. **Files** are kept in the store artifacts already use (25 MB each). An agent's runner copies them into the
    workspace.
15. **Status and asks.** A personal agent's asks wait for its owner, and everyone waiting sees the status and until
    when.
16. **Direct messages** sit in a group at the bottom of the sidebar.

## Built

All twelve slices were built on 15 December 2026, each with its tests, a live check with a real harness where an agent is
involved (OpenCode 2.4.1), and screenshots under `docs/screens/everyday-conversation/`. The planned change is applied and
removed. Two things were added on the way, both shown in the prototype: a mention added in an edit gives that agent the
work (slice 3), and `cowork_tag_post` lets the agent answering a forum post tag it from the forum's list (slice 11).

## Pull requests, in order

Each is one logical piece, with its tests, CI green, a live check and screenshots of the real app, as AGENTS.md says.

1. **Reactions, and agents' 👀.** Rosa reacts 🎉 to Sam's post and Sam sees it at once; reviewer's 👀 shows it took Rosa's
   message.
2. **✅ and 🛑 signals.** Rosa's ✅ on reviewer's answer resolves the thread; Sam's doesn't.
3. **Edits with history, telling the agent.** Rosa adds a rule to a message reviewer is working on; reviewer gets it.
4. **Activity.** Asks, requests, mentions, replies and direct messages in one list, with what needs you first.
5. **Later: saved, pins, your own reminders.** Rosa saves Priya's question and is reminded at 11; Sam's checklist is
   pinned.
6. **Direct and group messages with people.** Rosa messages Sam; nobody else sees it.
7. **DMs with agents.** Each message to reviewer is its own thread; Rosa's mention of fixer asks Sam.
8. **Scheduled messages.** Rosa's Friday message to scribe is sent at 4 PM, and scribe starts then.
9. **Reminders from agents.** reviewer sets Rosa a reminder for Monday; Rosa cancels it.
10. **A richer composer and files.** Rosa drops a CSV on reviewer and it's in the workspace.
11. **Forum channels.** Priya posts a question with a tag; it sorts to the top, and scribe answers first.
12. **Status, and custom emoji.** Rosa's "on leave" shows wherever someone waits on reviewer.
