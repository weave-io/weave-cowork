# A mention that can't reach the agent: tell only who asked, and ask whoever can fix it

**Status:** prototype · **Contexts:** Conversation, Agents, Projects · **Updated:** 2026-12-12

**In one line:** when Rosa mentions an agent that won't or can't take the work, only Rosa is told why, and whoever can
fix it gets a request with one button in their inbox.

## Why

Today `Dispatcher.Post` decides, in the same append as `MessagePosted`, whether each mentioned agent may take the work:

- `Refusal()`: the agent's grant in the channel's project takes work only from its owner, or only from the project's
  members. The result is `WorkRefused`.
- `Unreachable()`: the agent isn't in the channel's project, isn't in the channel, or has no runner. The result is
  `MentionUnreachable`.

Both open a thread on the post (`ThreadStarted`), and `ThreadProjection` writes the reply as a `notice` post authored by
the agent. Everyone in the channel sees it, and `PostItem.vue` shows it as "researcher: researcher only takes work from
Alex Morgan.", as if the agent had spoken, though it never ran. Nobody who could change it is told: the mentions inbox
(`UnreadProjection`) doesn't include refusals.

## The user's decisions (12 December 2026)

1. When Rosa mentions @researcher and the work is refused or can't reach the agent, **only Rosa sees it**: not the
   channel, and not as a post by the agent.
2. **Yes:** whoever can fix it gets a request with a button, in their inbox:
   - the agent's **owner**, when the grant is "owner only": let others give it work;
   - a **lead**, when the grant is "members only": add Rosa to the project;
   - a **lead**, when the agent isn't in the project: add the agent;
   - **whoever manages the channel**, when the agent isn't in the channel: add it.

   The recommendation agreed with it said there's no request for "no runner": the owner sees that on the agent itself.
   That is put to the user again below.

## What it could look like

The prototype is [`mockups/cowork/mentions-that-cant-reach.html`](../../mockups/cowork/mentions-that-cant-reach.html).

1. Rosa writes "@researcher compare how the cart and the refunds round VAT" in #checkout-app. researcher is Alex's agent
   and in Checkout app takes work only from Alex.
2. No thread opens. Under Rosa's post, a line only Rosa sees: "researcher didn't take this: in Checkout app it only
   takes work from Alex Morgan. Alex has been asked to let others give it work."
3. Sam, and everyone else in the channel, see Rosa's post and nothing else.
4. Alex's Mentions row counts one more. The dialog has "Needs you" above the mentions: Rosa's post, why researcher
   didn't take it, and **Let anyone in Checkout app give it work** (or **Not now**).
5. Alex presses it. The grant changes as it would in the project's settings; the request says "Done".
6. Rosa's line turns green: "Alex Morgan let researcher take work from anyone in Checkout app."
7. The other reasons work the same way, each with its own button and its own fixer (step 7 of the prototype).

## How it fits CoWork

- **The facts stay where they are.** `WorkRefused` (Agents) and `MentionUnreachable` (Conversation) are still written by
  `Dispatcher.Post`, with the same fields. What changes is how they are read.
- **Telling Rosa is a view.** A new projection reads `WorkRefused` / `MentionUnreachable` into "private lines": rows
  for the person who asked (the event's `on_behalf_of`), keyed by their post. The channel's posts no longer get a
  `notice` for them, and the post list returns a person's own private lines with their posts. Closing one is the
  person's own fact on `person-{id}` (as `ChannelRead` is).
- **The request is a view too: a to-do list per person**, not a stored notification. The same projection works out
  who can fix each one (owner, leads, channel managers, admins) from the stored facts, and drops a request once the
  thing it asks for is true (`AgentGrantsChanged`, `ProjectMemberAdded`, `AgentAddedToProject`, `MemberAdded`),
  whoever did it and however. "Not now" is the person's own fact on `person-{id}`.
- **The fix is a normal command with its own event**, the one the settings screens already use:
  `PUT /projects/{id}/agents/{agentId}` (`AgentGrantsChanged`), `PUT /projects/{id}/members/{memberId}`
  (`ProjectMemberAdded`), `PUT /projects/{id}/agents/{agentId}` for adding (`AgentAddedToProject`),
  `PUT /channels/{id}/members/{memberId}` (`MemberAdded`). The same access checks apply; nothing new may be done from
  a request that couldn't be done from settings.
- The Mentions dialog gets a "Needs you" section; its count is in the Mentions row.
- Out of scope: moving posting's decisions into policies (the wider event-modelling redesign).

## New words

- **request**: something only a person can do, shown in their inbox with one button, that would let an agent take work
  it couldn't. Not "ask": an ask is an agent's permission request in a thread.
- **private line**: what only the asker sees under their post when an agent didn't take it.

## Unknowns

1. **Does a thread still open on Rosa's post when no agent took the work?**
   - *No thread* (recommended): the post stays a plain post; nothing to open, nothing empty in the thread list. Costs a
     change in `Dispatcher.Post` (no `ThreadStarted` when every mentioned agent was refused or unreachable).
   - *A thread opens, empty to everyone but Rosa*: no change to posting, but an empty thread in everyone's list.
2. **Refusals already stored as channel notices** (stored events never change; this is how they are read):
   - *Read them the new way* (recommended): on the next rebuild they become private lines for whoever asked, and the
     old notices leave the channel. Requests are made only for new ones, so nobody gets a pile of old to-dos.
   - *Leave the old notices as they are*: the projection keeps writing notices for events before a cut-off position.
3. **Does Rosa's private line say who to ask?**
   - *Yes, by name, and that they've been asked* (recommended, shown in the prototype).
   - *Only why*, without naming anyone.
4. **No runner:** *no request; the owner sees "no runner" on the agent* (recommended, as agreed), or a request to the
   owner too.
5. **Who gets "add the agent to the project"?** Today only a lead who owns the agent, or an admin, may add it.
   - *Its owner if they lead the project, and admins* (recommended): the button only goes to people who may press it.
   - *Every lead*, with the rule changed so any lead may add any agent that takes work from "anyone".
6. **After the fix, does Rosa have to ask again?**
   - *Rosa is told and asks again* (recommended): nothing is sent to an agent that its fixer didn't see.
   - *An "Ask again" on the line sends the original post*: one click, but more to build.

## Where it came from

- A design conversation about modelling CoWork with event modelling (Fleet session on andromeda, 12 December 2026):
  `WorkRefused` is a fact in Agents; telling Rosa is a state view; the fixer's request is a person-driven to-do.
- The code: `src/CoWork.Server/Dispatcher.cs` (`Refusal`, `Unreachable`, `Post`), `ThreadProjection.cs`,
  `UnreadProjection.cs`, `web/src/components/PostItem.vue`, `web/src/components/modals/Mentions.vue`.

## History

- 2026-12-12 · prototype · written down from the user's two decisions; prototype and unknowns put to the user.
