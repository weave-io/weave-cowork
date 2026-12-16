# Side conversations: talk privately with an agent about a thread

**Status:** built · **Contexts:** Conversation, Agents, Runners · **Updated:** 2026-12-16

**Agreed on 16 December 2026** with every recommendation below, and **built** the same day from
[the build brief](../../docs/build/side-conversations.md): #240 (Talk privately), #245 (it reads the thread because you
can), #244 (beside the thread), #255 (new since it last read) and #248 (a draft reply). The board is
[side-conversations.html](../../docs/architecture/event-model/side-conversations.html).

**In one line:** from any post or thread, talk privately with an agent about it. The agent reads the thread when it
needs to and can write you a draft reply, and nobody in the thread sees any of it.

## Why

Someone following a thread often wants to ask "what does this mean?" or "what am I missing?" without asking in front of
everyone, and without interrupting the agents working there. Today they can get most of the way by hand:

- **Direct messages with agents are built** (`src/CoWork.Server/Api.Direct.cs`, everyday conversation slice 6). These
  are your own personal agent, or a team agent in a project you're in that it's enabled in. Nobody else sees them,
  admins included. Each message in a direct message with one agent opens its own thread (`Dispatcher.cs`), so each is
  its own harness session.
- **An agent can read a thread** with `cowork_read_channel({ threadId })` (`src/CoWork.Server/Mcp.cs`), but only in a
  channel it takes part in (`Visible()`: the channel's audience).
- The thread's ⋯ menu has "Copy link to thread"; you'd paste it into the direct message and hope the agent picks the id
  out of the URL.

What's missing: starting it from the thread, telling the agent which thread and post it's about, letting your
assistant read a thread you can see but it can't, keeping it current as the thread moves on, and a way back into the
thread that doesn't speak for you.

## What it could look like

The prototype is [`mockups/cowork/side-conversations.html`](../../mockups/cowork/side-conversations.html).

1. Rosa's thread in #checkout-app, "Refunds round VAT differently from the cart", has fixer (Sam's agent) and reviewer
   (a team agent) in it. Alex is following along and is lost on the rounding talk.
2. Alex points at fixer's message and presses **Talk privately** (also in the thread's ⋯ menu). The menu offers the
   agents Alex could message directly anyway: their own researcher, and reviewer. fixer is greyed out: it's Sam's.
3. A side conversation opens as a tab beside the thread, only for Alex ("researcher · only you"). The reply box says
   which message it's about. It is stored as Alex's direct message with researcher and is listed under Direct messages
   too.
4. researcher gets the message with the thread and post it's about, reads the thread with its tool, and answers in
   plain words, citing the posts it used. A cite jumps to that post. The thread itself hasn't changed.
5. The thread moves on (three new replies). Alex asks a follow-up; researcher is told 3 replies are new since it last
   read, reads only those, and spots a gap nobody has raised.
6. Alex asks for a reply raising it. researcher writes a **draft**, not a post.
7. "Put it in my reply box" puts the draft in Alex's reply box in the thread. Alex sends it, as Alex.
8. Rosa sees Alex's reply and fixer's answer, and no sign of the side conversation.
9. For a thread in #payments-incidents, a private channel researcher isn't in: researcher may read this one thread
   because Alex can, for this side conversation only (recommended), or it can't, and Alex adds it or pastes what
   matters.

## How it fits CoWork

Drawn as an event model; nothing here is built yet.

- **Command `TalkPrivately`** (Conversation), sent by the screen with the agent, the thread, the post (optional) and
  the text. The decision checks that the person can see the thread and may message the agent directly (the rules in
  `DirectAgentProblem`). Its events are the ones a direct message already produces: `ChannelCreated` and `MemberAdded`
  when there's no direct message yet, then `MessagePosted` in it, now with `about: { threadId, postId }`. The mention
  policy gives the agent the task as it does for any direct message.
- **The agent is told what it's about, not given it.** `Dispatcher.Wrap` adds `about-thread`, `about-post` and
  `new-replies` attributes to `<cowork-message>`, as it already does for a canvas or artifact quote. The agent pulls the
  thread with `cowork_read_channel` (rule 3).
- **"New since it last read"** needs a fact: `cowork_read_channel` on a thread records `ThreadReadByAgent { task,
  thread, upTo }`. A view keeps the last post each side conversation's task has read, and the wrap counts from it.
- **Reading on your behalf** (unknown 4, recommended): `cowork_read_channel` also allows a thread when the task's
  direct-message thread is `about` it and that task's person can see it now. This is a **tension**: an agent's boundary
  is widened by a person's, for one thread. Mark it in `crossings.c4` and in the model's flow.
- **The draft:** a new tool `cowork_draft_reply({ text })` sends a command whose event, `ReplyDrafted`, is in the
  person's own stream (`person-{id}`), like other per-person facts. A view puts it in that person's reply box for the
  thread. Sending it is an ordinary `MessagePosted` by the person. The agent never posts in the thread from a side
  conversation.
- **The tab beside the thread** reads a view: side conversations by person and thread, built from `MessagePosted.about`
  in direct messages. Only that person reads it.
- **What stays:** who may message which agent, who can read a direct message, one harness session per piece of work,
  and the thread's own harness sessions, which never hear about it.
- No harness, pool kind or vendor name crosses into the server: it's the same `cowork_read_channel` tool and the same
  wrap. A planned change in `docs/architecture/model/proposals/` comes once the user picks the direction.

## New words

Settled on 16 December 2026 and added to AGENTS.md:

- **side conversation** (Conversation): a direct message with an agent about one thread, started from that thread and
  shown beside it only to the person who started it. The button is **Talk privately**. Not "ask privately": an ask is
  an agent's permission request.
- **draft reply** (Conversation): text an agent writes for a person's reply box in a thread; it posts only when that
  person sends it, as them.

## Decided (16 December 2026)

The user took every recommendation (marked below).

1. **Which agents can you talk to privately?**
   - **(A) Any agent you could already message directly: your own personal agent and team agents in a project you're
     in (recommended).** Someone else's personal agent stays greyed out with the reason.
   - (B) Only your own personal agent. Simplest, but someone without one can't use it.
   - (C) Only agents already in the thread. They may know the context, but it leaves out your own assistant.
2. **A new harness session, or the thread's own?**
   - **(A) A new harness session that reads the thread through a tool (recommended).** Even when it's the same agent,
     the thread's harness session never hears what you asked, so it can't repeat it there, and work in progress isn't
     interrupted.
   - (B) Whisper into the thread's own harness session. It knows everything already, but what you asked can leak into
     what it says publicly, and it waits for the agent's turn to end.
3. **Where does it show?**
   - **(A) Beside the thread as a tab only you see, and under Direct messages too, stored as your direct message with
     the agent (recommended).**
   - (B) Only under Direct messages, with a link back. Nothing new on the thread, but you lose sight of it while you
     talk.
4. **What may the agent read?**
   - **(A) The thread it's about, because you can see it, for this side conversation only (recommended).** It stops when
     you lose access, and it says where the text goes ("your laptop, where researcher runs"). A tension, marked.
   - (B) Only channels it takes part in, as built. Safe, but in a private channel the agent isn't in it can't help.
5. **How does it keep up as the thread moves on?**
   - **(A) Each message says how many replies are new since it last read, and it reads them itself (recommended).**
   - (B) Push every new reply to it. Always current, but it costs tokens and goes against rule 3.
   - (C) Nothing: it rereads if it thinks to.
6. **How does something get back into the thread?**
   - **(A) A draft in your reply box; you send it as you, with no "drafted by" mark (recommended).**
   - (B) The same, with "drafted with researcher" under the reply.
   - (C) The agent posts in the thread itself. No: that's the disturbance this avoids, and it would speak for you.
7. **Does anyone in the thread know?**
   - **(A) No (recommended).** As for any direct message, a personal agent's owner can read its threads, because they
     run on the owner's machine.
   - (B) A quiet "Alex is talking to researcher about this" on the thread.
8. **What's it called?**
   - **(A) Button "Talk privately"; the thing is a side conversation (recommended).**
   - (B) An "aside".
   - (C) No new word: "a direct message about this thread".

## Where it came from

- The user, 16 December 2026: "sometimes I would like to personally ask an agent a question … without disturbing the
  thread itself … have the agent refer to that thread and almost be my personal assistant."
- What's built: direct messages with agents ([everyday conversation](../everyday-conversation/README.md), decisions 5–8),
  `cowork_read_channel` and its boundary (`src/CoWork.Server/Mcp.cs`), quotes in the wrap (`Dispatcher.Wrap`).
- Related: [knowledge and answers](../knowledge-and-answers/README.md) (Slack AI answers from what the asker may see);
  [messages never lost](../messages-never-lost/README.md) (drafts that follow you).

## History

- 2026-12-16 · prototype · written down from the user's question; prototype and unknowns put to the user.
- 2026-12-16 · agreed · the user took every recommendation and said to build it; words settled; build brief written.
- 2026-12-16 · built · all five slices: #240 (Talk privately), #245 (it reads the thread because you can), #244 (beside
  the thread, cites as chips in the text), #255 (new since it last read) and #248 (a draft reply); the planned change is
  applied and removed.
