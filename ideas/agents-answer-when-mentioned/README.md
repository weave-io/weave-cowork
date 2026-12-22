# Agents answer only when mentioned: a thread works like a channel

**Status:** built (#PRNUM) · **Contexts:** Conversation, Agents, Runners · **Updated:** 2026-12-22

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
3. Rosa mentions fixer again. It's told it can read the whole thread and that 3 replies are new, reads, and answers.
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
- **What it can read:** on every mention in a thread, the prompt says the agent can read the whole thread with
  `cowork_read_channel({ threadId })`, and how many replies are new since its last turn there and the post to read after for
  only those, as a side conversation's does (`Dispatcher.About`). Nothing is pasted (AGENTS.md rule 3). The tool returns every
  post of a thread, with no limit (`Mcp.Read`; its `limit` is for channels), so nothing more is needed to reach the start.
- **A done thread** reopens when a task takes a reply (`Tasks.TakeReply`), so talk between people no longer reopens it.
- **Words that describe the old rule:** AGENTS.md ("Every reply in the thread is a prompt to that session"), `README.md`,
  the reply box's "Queue a reply for when researcher finishes…", and the model's Take reply contract
  (`docs/architecture/model/contexts/conversation.c4`) change in the pull request that builds it. No part or contract is
  added, so there is no planned change in `proposals/`.

Unchanged: an edit that adds a mention gives the work; an agent's mention of another agent, with at most 3 agent turns in
a row; ✅ and 🛑; answering an ask.

## As built

- **The mention policy** (`Dispatcher.MentionPolicy`) gives a reply only to the agents it mentions. In a direct message between
  one person and one agent (`Dispatcher.OnlyAgentIn`), a side conversation included, every message counts as mentioning it, so
  a reply there gets 👀 too, and a refusal its private line.
- **What a mention says** (`SinceItsLastTurn`): `new-replies="3"` and `this-thread="…"` on `<cowork-message>`, for a person's
  mention and another agent's. New means: by someone else, posted since the agent's last turn there started, so what people said
  while it worked counts. An ask's answer or an edit it was told about doesn't say how much is new, so it doesn't count as having
  told it. A direct message with one agent has no such line: it gets every reply.
- **Under the reply box** (`WhoGetsThis.vue`): "Only people get this. Give it to @fixer", "fixer gets this, and is told 3 replies
  are new in the thread", "fixer gets this when it finishes". The server's count and the line's are the same (`knowsUpTo`).
- **Under a canvas:** the mention is the agent's that made the canvas; for one a person opened (a document, a whiteboard), Turn
  into's default agent. Words that already mention an agent are posted as typed. In a thread with no agent they go to people only.
- **Editing a reply** offers "Tell fixer about the change" only when fixer was given that reply.
- **Not done:** the line doesn't know whom an agent takes work from. When it takes work only from its owner, someone else still sees
  "fixer gets this", and the private line tells them it didn't, as in a channel.

## New words

None.

## Decided (22 December 2026)

1. **Every follow-up needs a mention**, an answer to an agent's own question included. The reply box says who gets the
   reply, with each agent's name to press. It never starts with a mention, and an agent that asked a question doesn't get the
   next reply by itself.
2. **A direct message with one agent, and a side conversation, need no mention.** A group message does.
3. **A mentioned agent can read the entire conversation, on every mention**: it is told so each time, with how many replies
   are new. The replies aren't pasted into its prompt.
4. **A forum's "answers every new post first" and automations still start an agent without a mention**, for the first answer.
   Replies after it need one.

## Where it came from

The user, 22 December 2026. The code: `src/CoWork.Server/Dispatcher.cs` (`MentionPolicy`, `Post`),
`src/CoWork.Server/Tasks/Tasks.cs` (`TakeReply`), `web/src/components/canvas/CanvasHost.vue`.

## History

- 2026-12-22 · prototype · the user set the rule; prototype and the four unknowns put to the user.
- 2026-12-22 · agreed · the user answered all four; to be built in its own session.
- 2026-12-22 · built · in #PRNUM.
