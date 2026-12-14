# Knowledge and answers: catch up, ask, and find what was decided

**Status:** prototype · **Contexts:** Conversation, Agents, Artifacts, Connections, Runners · **Updated:** 2026-12-14

**In one line:** people catch up on what happened while they were away, ask a question and get an answer with sources
from an agent that reads only what they may see, and find decisions recorded as they happened, in a library per
project that scribe keeps.

Prototype: [`mockups/cowork/knowledge-and-answers.html`](../../mockups/cowork/knowledge-and-answers.html) (19 steps
with Play, plus free clicking; switch between Rosa, Sam and Jun, a guest). Screenshots:
[`docs/screens/ideas/knowledge-and-answers/`](../../docs/screens/ideas/knowledge-and-answers/).

## Why

CoWork keeps threads small, which is right for the work, but what's learnt is spread over hundreds of them. Today you
can search them (Ctrl+K: outcomes first, then threads, then messages, limited to what you may see) and a resolved thread
has an outcome. Nothing tells Rosa what happened in the week she was away, nobody can ask "what did we decide about
refunds?" and get the decision with where it came from, and a decision lives only as a sentence in a reply.

What's there today, from the code:

- `src/CoWork.Server/SearchProjection.cs`: an FTS5 index of messages, agent answers and outcomes (`ThreadResolved`
  title and summary). Who may see a document isn't stored: it follows from the channel, checked in the query.
- `src/CoWork.Server/Search.cs`: `SearchQuery.Parse` (`in:#channel`, `from:@someone`, `is:thread`, "phrases") and
  `Search.Run`, with visibility as SQL: `Access.SeesChannel` for a person, `Search.AgentSees` (the channels the agent
  takes part in) for an agent.
- `src/CoWork.Server/Mcp.cs`: `cowork_search` runs as the agent (`Search.AgentSees`), not as whoever asked it;
  `cowork_resolve_thread` writes the outcome.
- `web/src/views/SearchView.vue`: the search page with outcome, thread and message results and filter chips.

## What it could look like

1. **A decision as it happens (9 Dec).** Sam, fixer and Rosa settle refund rounding in a thread. Sam picks **Record as
   decision** on his post: a title, what was decided, who decided, and the older decision it replaces. It shows under
   the post, in Checkout app's decision log and in search. No agent needed.
2. **An agent waits on a person.** researcher resolves "Compare tax APIs"; scribe only *suggests* recording "Use
   Tallyrate for EU tax". The suggestion waits for whoever answers for scribe in that thread (Rosa, who started it); she's
   away, so Sam sees "waiting for Rosa".
3. **Rosa catches up (14 Dec).** #checkout-app says "You were away 7 days" and offers **Catch up**: first what waits on
   her (fixer's ask to run a migration, Sam's request for Linear team PAY, scribe's suggested decision, each answerable
   there), then what was decided, what's done, what's still open. These are facts from CoWork's events, with no model.
   On top, scribe's recap, read as Rosa, with a numbered source on every sentence.
4. **Sam asks "what did we decide about refunds?"** in the search box. scribe answers: the decision, the thread, the
   Linear issue (CHK-231) and the PR (lumen/checkout #240), each cited. "How this was answered" shows it read as Sam:
   his channels, Checkout app's standing access, the tool calls, and that the answer is his until he shares it.
5. **The same question, three people.** Rosa gets one more sentence (she's in Payments API); Sam's answer never hinted
   it existed. Jun, a guest in #checkout-design only, gets one sentence from that channel and no "some results are
   hidden".
6. **Awkward cases.** Linear doesn't answer in time: the answer says so, leaves it out and offers Try again. Nothing
   recorded about a refund SLA: scribe says so, shows the closest draft page, and offers to ask the channel.
7. **Across tools.** Under the answer, ordinary search results, now with GitHub and Linear through Lumen Labs'
   connections, only from the project's standing access. Rosa, a lead, can add Linear team PAY from there; Notion shows
   as not connected.
8. **The library.** Checkout app's library: "How refunds are rounded" is a page kept by scribe; every paragraph says
   which decision or outcome it came from; each change can be compared or undone; "Edit together" opens the shared
   editor from [Writing together](../writing-together/README.md). The decision log lists current, replaced and
   suggested decisions. Jun's library has one page: an entry shows only when every source is one you may see.
9. **scribe's boundary**, in sentences: reads as whoever it answers, writes only the library, suggests but never
   records decisions, never writes outside, and isn't in projects it wasn't added to (Payments API's library is empty
   and says why).

## How it fits CoWork

As an event model (commands → events → views; automations read views and send commands):

| Piece | Command | Events | Views | Automation |
|---|---|---|---|---|
| Record a decision | `RecordDecision` (a person, from a post or an outcome) | `DecisionRecorded`, `DecisionReplaced`, `DecisionRemoved` in the project's stream | decision log, the decision card on the post, search (a new `decision` document) | none |
| scribe suggests | `SuggestDecision` (scribe, from an outcome) | `DecisionSuggested` in the thread's stream | asks waiting on a person, catch-up | "whenever a thread is resolved, give scribe the outcome" |
| Catch up | `MarkCaughtUp` | `CaughtUp` (a read marker) | catch-up, built from events that exist (`ThreadResolved`, `PermissionRequested`, requests, mentions, `DecisionRecorded`) | none |
| A recap | `WriteRecap` | `RecapWritten` (who it was for, what it cites) | the recap on catch-up | scribe, when catch-up is opened after a time away |
| Ask a question | `AskQuestion` | `QuestionAsked`, `QuestionAnswered` (sources, read-as) in the asker's own stream | the answer, the asker's history | scribe answers |
| Library pages | artifact commands as today | artifact versions, `LibraryPageChanged` (from which decision or outcome) | the library | "whenever a decision is recorded, update the pages that cite the old one" |

- **Agents:** scribe is an ordinary **team agent** (made by an admin, enabled per project). The new part is that its
  harness session for a question gets a thread token that **reads as** the asker: `cowork_search`, a new
  `cowork_decisions`, `cowork_read_thread` and the library tools filter by the asker's `Access.SeesChannel`, within the
  projects scribe is added to. Today `cowork_search` uses `Search.AgentSees`; that stays for every other thread.
- **Who answers approves:** scribe's suggestions are asks to whoever answers for it in that thread (who started it, then
  a lead). For a question, the asker answers for it.
- **Conversation:** decisions, catch-up, the search box that also asks. Search gets a `decision` document kind next to
  `message` and `outcome`.
- **Artifacts:** a library page is an artifact (versioned, shown on the sandboxed origin). Writing one together is
  Writing together's work, not this idea's.
- **Connections:** outside results go through the tool gateway with the task's access, live (nothing indexed), only
  resources in the project's standing access. That covers GitHub and the Linear MCP kind today; connection packages
  (in flight) would add more kinds without server changes. No vendor in the server.
- **Runners / Sandboxing:** answers need to start in about a second; a cold sandbox doesn't. See unknown 2.
- **Architecture:** a "reads as" claim on the thread token, a decision stream per project, and the library are changes
  to the model. The planned change (`docs/architecture/model/proposals/`) comes once the user agrees a direction.
- **What changes for existing data:** nothing is rewritten. Outcomes stay outcomes. Decisions start empty; scribe can
  offer to suggest decisions from past outcomes once, each one confirmed by a person (unknown 6).

## New words

None of these is settled until the user agrees.

- **question** and **answer** (proposed): what someone asks in the search box, and scribe's reply with sources. Not
  "ask", which in Agents already means a permission card.
- **decision** (proposed): a choice recorded in a project by a person, with who decided, its sources, and what it
  replaces. **suggested decision**: one scribe proposes and a person confirms.
- **catch-up** (proposed): the view of what happened since you last read, built from events. **recap** (proposed):
  scribe's written summary on top of it, with sources.
- **library** (from scribe-and-the-library, still proposed): a project's pages, decision log and topics. A **library
  page** is an artifact page kept in the library, so "page" keeps the meaning it has in Artifacts.
- **reads as** (proposed): an agent reading with the permissions of the person it's answering.
- **guest** isn't CoWork's word yet (Identity has no guests); the prototype uses it for someone invited to one channel.
  Guests are designed in [Working with other organisations](../other-organisations/README.md); an answer for a guest
  follows the same "reads as" rule.

## Unknowns

1. **Whose permissions an answer uses.** (a) the asker's, within the projects scribe is added to (recommended: nobody
   learns anything from an answer they couldn't find themselves); (b) scribe's own (simpler, but Sam could learn what's
   in Payments API); (c) the intersection with the channel the answer is shared into. Cost of (a): a "reads as" claim on
   the thread token and every CoWork tool honouring it, about a slice.
2. **How scribe runs for questions.** (a) a full team agent thread per question, cold sandbox (works today, 5–15 s to
   first words, costly); (b) one warm sandbox for scribe serving each question as its own harness session with its own
   token (recommended: about a second, still an agent and still behind the runner's adapter); (c) the server answers
   through the gateway without a harness (fastest, but it's not an agent and puts a model loop in the server).
3. **When search answers.** (a) only when you press Ask or end with "?" (recommended: plain search stays instant and
   free); (b) on every search (Slack's search answers; costs model tokens per search).
4. **Who may record a decision.** (a) anyone who sees the thread, and the thread's people can edit or remove it
   (recommended); (b) only leads; (c) also agents, directly. scribe suggesting and a person confirming is in all three.
5. **Library: per project or server-wide.** (a) per project, with topics that cross projects shown only to people in
   all of them (recommended, matches how leads already own a project); (b) one server-wide library with per-entry
   visibility (the collaboration plan's earlier recommendation); (c) per channel.
6. **Old outcomes.** (a) leave them, decisions start now (recommended); (b) scribe suggests decisions from the last 90
   days of outcomes once, for leads to confirm; (c) turn every outcome into a decision (noisy: most outcomes aren't
   decisions).
7. **Outside tools and their own permissions.** Connections are the company's accounts, so Linear and GitHub only know
   "CoWork", not Sam. (a) only resources in the project's standing access, shown to people who can see that project,
   queried live (recommended for the first version; CoWork's permission, not the tool's); (b) people's own accounts so
   each tool applies its own permissions (decided 13 Dec 2026 as not in the first version; needed later for tools like
   Notion or Drive where pages are private per person); (c) index outside content with copied permissions, as Glean
   does (fast, but stale permissions and a copy of everything).
8. **How long answers and recaps are kept.** (a) the asker's own history for 30 days, then gone, unless shared
   (recommended); (b) kept like posts; (c) not kept at all.

## What it would take

Thin slices, in order, each with its demo sentence:

1. **Decisions** (Conversation, Projects): Record as decision on a post or outcome, replaces, the decision log, search
   finds decisions first. *"Sam records 'round each line half-even' on his post, and Rosa finds it in Checkout app's
   decision log."* No model.
2. **Catch-up, facts only** (Conversation): since you last read: waiting on you, decided, done, still open, mentions.
   *"Rosa comes back after a week and answers fixer's ask from catch-up before reading anything else."* No model.
3. **Answers that read as the asker** (Agents, Runners, Sandboxing): scribe in a warm sandbox, a "reads as" token,
   answers with sources in the search box, CoWork only. *"Sam and Rosa ask the same question and get different answers,
   neither hinting at the other's."*
4. **Recaps** (Agents, Conversation): scribe's recap on catch-up and on a thread or channel, citing the facts.
   *"Rosa reads a five-sentence recap of her week and clicks through to the decision."*
5. **Suggested decisions** (Agents): scribe suggests a decision from an outcome; it waits for who answers.
   *"scribe suggests 'Use Tallyrate'; it waits for Rosa, and she records it from catch-up."*
6. **The library** (Artifacts): pages kept by scribe from decisions and outcomes, sourced paragraphs, compare and undo,
   topics. Editing together comes from Writing together. *"The refunds page changes the moment Sam records the decision,
   and Rosa undoes one paragraph."*
7. **Outside tools in search and answers** (Connections): GitHub and Linear through the tool gateway, live, standing
   access only, with a request when a resource is missing. *"Sam's answer cites CHK-231 and PR #240; Linear being down
   says so."*

## Where it came from

- The whole-product map, area "Knowledge and answers" (session "The Future", 14 Dec 2026).
- [scribe and the library](../scribe-and-the-library/README.md) and its screens in `mockups/cowork/collab.html`
  (Library); [quotes and notes](../quotes-and-notes/README.md) (quotes the library can show).
- [Writing together](../writing-together/README.md) for editing library pages together; connection packages (in
  flight) for more outside tools.
- Research (as of 14 Dec 2026):
  - Slack AI: recaps of chosen channels daily, thread and channel summaries with decisions, action items and links back,
    search answers with citations; it uses public channels plus the asker's own private ones and DMs, never more than
    search returns; recaps kept 90 days. <https://slack.com/blog/news/slack-ai-has-arrived>,
    <https://www.eesel.ai/blog/slack-ai>, <https://jazz.security/dlp-explained/dlp-basics/is-slack-ai-safe-for-company-data/>
  - Glean: connectors mirror each source's permissions into its index and check them at query time, or query the source
    live (federated); its MCP server can't go beyond the user's own identity.
    <https://docs.glean.com/connectors/about>, <https://docs.glean.com/connectors/key-terms>,
    <https://docs.glean.com/administration/platform/mcp/security>
  - Notion Enterprise Search: answers from the workspace and connected apps (Slack, Drive, GitHub, Jira, Linear), always
    citing sources, only what you may see. <https://www.notion.com/help/enterprise-search>
  - Linear Pulse: a personal feed of project updates with daily or weekly AI summaries in the inbox (also as audio).
    <https://linear.app/docs/pulse>, <https://linear.app/changelog/2025-04-16-pulse>
  - The landscape research, sections 8 (docs and knowledge) and 10 (search and AI answers):
    `ideas/sources/collaboration-landscape.md` in the whole-product work.

## History

- 2026-12-14 · prototype · written up with its clickable prototype, from the whole-product map.
