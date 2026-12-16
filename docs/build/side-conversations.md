# Build brief: side conversations

[ideas/side-conversations](../../ideas/side-conversations/README.md), which the user agreed on 16 December 2026 with
every recommendation, and said to build ("let's build this").

- **Prototype:** [mockups/cowork/side-conversations.html](../../mockups/cowork/side-conversations.html), with "Beside
  the thread" and "This thread, because you can" chosen. Build what it shows, and nothing more.
- **Planned change:** `sideConversations`, applied slice by slice and removed when the last part was built; its flows are
  in [docs/architecture/model/views.c4](../architecture/model/views.c4).
- **Event-model board:**
  [docs/architecture/event-model/side-conversations.html](../architecture/event-model/side-conversations.html).

**The demo sentence:** Alex presses Talk privately on fixer's message in Rosa's thread and picks researcher. A tab only
Alex sees opens beside the thread. researcher reads the thread, including one in a private channel it isn't in, and
answers with cites. When the thread moves on, it's told how many replies are new. It drafts a reply, which Alex sends
from the thread as Alex. Nobody in the thread sees any of it.

## The decisions (16 December 2026)

1. **Which agents:** any agent you could already message directly: your own personal agent, and team agents in a project
   you're in that they're enabled in. Someone else's personal agent is greyed out with the reason
   (`DirectAgentProblem`).
2. **A new harness session**, never the thread's own. The thread's harness sessions never hear about it.
3. **Beside the thread**, as a tab only you see ("researcher · only you"), and under Direct messages too. It is stored as
   your direct message with the agent: a thread in that direct message, per "a DM with an agent is a thread per message".
4. **What it may read:** the thread it's about, because the person can see it now, for this side conversation only. It
   stops when they lose access. The screen says where the text goes (a personal agent: "your machine, where researcher
   runs"). This widens an agent's boundary by a person's: a tension, marked in the model.
5. **Keeping up:** each message tells the agent how many replies are new since it last read the thread; it reads them
   itself (rule 3).
6. **Back into the thread:** a draft reply in the person's reply box; they send it as themselves, with no "drafted by"
   mark. The agent never posts in the thread from a side conversation.
7. **Nobody in the thread knows.** As for any direct message, a personal agent's owner can read its threads.
8. **Words:** button **Talk privately**; the thing is a **side conversation**; the agent's text is a **draft reply**
   (AGENTS.md).

## Pull requests, in order

Each is one logical piece, in its own Fleet session, with its tests, CI green, a live check with a real harness
(OpenCode 2.4.1, `tests/live/lib.mjs`) on andromeda, and screenshots of the real app under
`docs/screens/side-conversations/`, as AGENTS.md says.

0. **The planned change and the board.** `proposals/side-conversations.c4` (diff `sideConversations`) with its flows,
   and `event-model/side-conversations.html`, each naming the other. Nothing built. *Runs beside slice 1.*
1. **Talk privately starts a side conversation.** "Talk privately" on a post's hover tools and in the thread's ⋯ menu,
   with the agent picker (who you may message; others greyed out with the reason). A command (`TalkPrivately`) checks
   that the person sees the thread and may message the agent, and produces what a direct message does today, with
   `about: { threadId, postId }` on `MessagePosted`. `Dispatcher.Wrap` adds `about-thread` and `about-post`. Until
   slice 3 it opens the direct message's thread. *Demo: Alex presses Talk privately on fixer's message, picks
   researcher, and researcher answers about that thread in their direct message; nobody in the thread sees anything.*
   **Built 16 December 2026:** `POST /api/threads/{id}/side-conversations {agentId, postId, body, clientId, projectId}`,
   live check `tests/live/side-conversations.mjs`.
2. **It reads the thread because you can.** `cowork_read_channel({ threadId })` also allows the thread a side
   conversation is about while its person can see it; the side conversation's banner says so and where the text goes.
   The tension goes in the model. *Demo: researcher answers about a thread in #payments-incidents, which it isn't in;
   after Alex leaves the channel, it can't read it.* After slice 1.
   **Built 16 December 2026:** the rule (`SideConversationAbout()` in `Mcp.cs`, `CoworkToolCalled` detail `onBehalfOf`) and
   the tension (`crossings.c4`); the banner comes with the tab in slice 3. Live check `tests/live/side-conversations.mjs`.
3. **Beside the thread.** A view of side conversations by person and thread; the thread pane's tabs ("Thread",
   "researcher · only you"), the private look, the about card and the reply box's about chip, the Direct messages row's
   "about …" line, and cites: posts the agent names jump to that post in the Thread tab (the thread's read output gives
   post ids to cite). *Demo: Alex talks to researcher in a tab beside the thread and clicks a cite to land on Sam's
   reply.* After slice 1.
   **Built 16 December 2026:** `GET /api/threads/{id}/side-conversations` (yours only, with whether the agent is in the thread's channel and
   whether it's personal, for the banner) and `GET /api/side-conversations` (the Direct messages line). Picking an agent in Talk privately opens
   the tab, where the first message is typed (the dialog is gone). An agent cites a post as `[post 221]`, which `cowork_read_channel`'s thread
   output says how to write; the web shows each cite as a chip where it stands in the answer (the prototype put them under it, but agents
   use a cite as a word in a sentence: "[post 3] identifies that …"). Live check `tests/live/side-conversations-beside.mjs`.
4. **New since it last read.** Reading a thread records how far the side conversation's task read
   (`ThreadReadByAgent`); the wrap adds `new-replies`; the Thread tab shows "3 new" while you're in the side
   conversation. *Demo: three replies later, researcher is told 3 are new and reads only those.* After slice 3.
   **Built 16 December 2026:** `ThreadReadByAgent {agentId, threadId, upTo, posts, first}` in the side conversation's stream, only when a
   read goes further; `side_reads` (migration 063); `cowork_read_channel({ threadId, after })` reads only the posts after one; every later
   message in a side conversation carries `about-thread` and, once the agent has read, `new-replies` (0 too) with the `after` call to make.
   `GET /api/threads/{id}/side-conversations` adds `newReplies` and `reads`, for the Thread tab's count and a line in the side conversation
   each time it read (the first read's line too, as the prototype's step 4 shows it). Live check `tests/live/side-conversations-new.mjs`.
5. **A draft reply.** A tool `cowork_draft_reply({ text })` in side conversations; `ReplyDrafted` in the person's
   stream; the draft card ("Put it in my reply box", Copy); the thread's reply box with "Drafted with researcher. It
   posts as you." The post is an ordinary post by the person. *Demo: researcher drafts a reply, Alex puts it in the
   reply box, edits a word and sends it; Rosa sees Alex's post and nothing else.* After slice 1.
   **Built 16 December 2026:** `DraftReplies.cs`, `GET /api/threads/{id}/drafts`, `draft-reply` on `/hubs/app`; the tool is offered (and
   named in the MCP instructions) only in a side conversation. Every draft is kept, newest last; "Put it in my reply box" replaces only an
   empty box or the draft put there last, untouched, and never what the person typed (it stays under the draft). Live check
   `tests/live/side-conversations-draft-reply.mjs`.

Slices 2, 3 and 5 run side by side once slice 1 is merged; 4 follows 3. A new question during a slice goes back to the
user; anything extra is asked about, not added.

## Built

Every slice is built and merged (16 December 2026), and the planned change is applied:

- #230: the idea and this brief.
- #232: the planned change and the board (slice 0).
- #240: slice 1, Talk privately starts a side conversation.
- #245: slice 2, it reads the thread because you can.
- #244: slice 3, beside the thread.
- #255: slice 4, new since it last read.
- #248: slice 5, a draft reply.

Choices made while building, within what the user agreed:

- **Every draft is kept** (slice 5), newest last, each a card under the agent's reply in its turn; a new draft never
  replaces an earlier one.
- **A draft only replaces an empty box or an untouched earlier draft** (slice 5): "Put it in my reply box" never
  overwrites what the person typed, which stays under the draft.
- **"Sent" is page state only** (slice 5): nothing is stored when a draft is sent. The post is an ordinary post by the
  person, and the draft card's "In your reply box · sent" lasts only as long as the page; after a reload the card offers
  the button again.
- **Cite chips sit in the text** (slice 3), where the agent wrote `[post 221]`, not in a row under the answer as the
  prototype showed: agents use a cite as a word in a sentence ("[post 3] identifies that …").
