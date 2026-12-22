# Agents answer only when mentioned: a thread works like a channel

**Status:** prototype · **Contexts:** Conversation, Agents, Runners · **Updated:** 2026-12-22

**In one line:** in a thread, an agent gets a reply only if the reply mentions it, so people can talk to each other there
without an agent answering.

## Why

The user, 22 December 2026: "an agent should never answer unless the agent is mentioned in a message". People also chat in
threads that have agents in them, and it's confusing when an agent answers what one person said to another.

It isn't a bug: it's the rule as built. `Dispatcher.Post` calls the mention policy with
`toTheThread: threadId is not null`, so each person's reply in a thread is offered to every agent in it (Take reply), and
each one that takes it gets it as a prompt. In a channel, only a mention does that.

## What it could look like

The prototype is [`mockups/cowork/agents-answer-when-mentioned.html`](../../mockups/cowork/agents-answer-when-mentioned.html).
Its reply box is live.

1. Today: Rosa and Sam talk in a thread, and fixer answers every message.
2. The new rule: the same talk, and fixer stays quiet. Under the reply box: "Only people get this. Give it to @fixer".
3. Rosa mentions fixer again. It's told 3 replies are new, reads them, and answers.
4. fixer asks a question. Rosa presses its name under the box and answers.
5. Rosa forgot the mention: editing the reply to add it gives fixer the work.
6. While fixer works, people talk and nothing is queued for it.
7. The box under a canvas posts with the mention.
8. In a direct message with one agent, no mention is needed.

## How it fits CoWork

- **The mention policy** (Conversation) stops sending Take reply to the thread's other agents. Give work, Take reply, their
  events and their streams don't change, and nothing stored is rewritten.
- **Direct messages:** `Dispatcher.Post` adds the one agent to who is asked only for a post that opens a thread. A reply in
  such a thread, side conversations included, reaches the agent only through the rule that goes, so it has to be added there.
- **The canvas's reply box** (`CanvasHost.vue`, "Ask researcher to change this…") posts with no mention and relies on the
  rule that goes. It has to post the mention, as Turn into already does. A canvas kind's `reply(text)` uses the same box.
- **What it missed:** the prompt gets a `new-replies` count and the post to read after, as a side conversation's does
  (`Dispatcher.About`), and the agent reads them with `cowork_read_channel({ threadId, after })` (AGENTS.md rule 3).
- **A done thread** reopens when a task takes a reply (`Tasks.TakeReply`), so talk between people no longer reopens it.
- **Words that describe the old rule:** AGENTS.md ("Every reply in the thread is a prompt to that session"), `README.md`,
  the reply box's "Queue a reply for when researcher finishes…", and the model's Take reply contract
  (`docs/architecture/model/contexts/conversation.c4`) change in the pull request that builds it. No part or contract is
  added, so there is no planned change in `proposals/`.

Unchanged: an edit that adds a mention gives the work; an agent's mention of another agent, with at most 3 agent turns in
a row; ✅ and 🛑; answering an ask.

## New words

None.

## Unknowns

1. **How do you follow up with an agent?** (A, recommended) the reply box says who gets the reply, with each agent's name to
   press. (B) The box starts with the mention when an agent's answer to you is last; faster with one agent, but left in by
   mistake it brings the noise back. (C) An agent that asked a question gets the next reply; a guess about who is meant.
2. **A direct message with one agent, or a side conversation?** (A, recommended) no mention needed; a group message needs
   one. (B) A mention there too: no exceptions, but silence without one.
3. **What does a mentioned agent know of what it missed?** (A, recommended) how many replies are new, and it reads them.
   (B) The replies pasted into its prompt, paid for each time. (C) Nothing.
4. **Agents someone set to answer without a mention** (a forum's "answers every new post first", an automation)? (A,
   recommended) keep both for the first answer; replies after it need a mention. (B) Remove both.

## Where it came from

The user, 22 December 2026. The code: `src/CoWork.Server/Dispatcher.cs` (`MentionPolicy`, `Post`),
`src/CoWork.Server/Tasks/Tasks.cs` (`TakeReply`), `web/src/components/canvas/CanvasHost.vue`.

## History

- 2026-12-22 · prototype · the user set the rule; prototype and the four unknowns put to the user.
