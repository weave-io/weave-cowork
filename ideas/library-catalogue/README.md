# The librarian's catalogue: filing and finding what CoWork knows, cheaply

**Status:** built (16 Dec 2026): the librarian role, #238; cards from agents' own threads, #250; the librarian files and confirms cards in filing rounds, and answers from the catalogue, #262; withdraw and correct, #260; card vectors, #264 · **Contexts:** Library (new), Agents, Conversation, Artifacts, Runners · **Updated:** 2026-12-16

**In one line:** a built-in team agent, the librarian, answers "what do we know about X, and what's the latest?" from a
catalogue that the server keeps. The catalogue holds the facts in finished threads and documents, with what each one
replaced, so an answer reads a few cards instead of every thread.

Prototype: [`mockups/cowork/library-catalogue.html`](../../mockups/cowork/library-catalogue.html) (14 steps with
Play; switch between proposals A, B and C on every view; a cost calculator; the decisions with recommendations).
Screenshots: [`docs/screens/ideas/library-catalogue/`](../../docs/screens/ideas/library-catalogue/).

## Decided (16 December 2026)

The user: "I agree with your recommendations, and I do believe there needs to be a term minted in our vocabulary like
Library, and it's a separate context." So every recommendation under Unknowns below, and:

- **Library is a bounded context of its own**, with its words settled in AGENTS.md (library, librarian, catalogue,
  card, fact, replaces, topic, filing queue, filing round).
- **Where filing rounds run** (decided 16 December 2026, asked during slice 4): one round per audience, so nothing leaks between audiences. A project's **public channels** share a round, every hour while their sources wait and none is open: Give work to the role holder, in a round thread in the project's **library channel** (a channel of its own kind, not in the sidebar, shown on the Library screen's Filing tab and readable by the project's members). Each **private channel** the librarian was added to gets its own round, inside that channel, only in an hour when it has something waiting, so exactly its members see it. A round files only its own sources and never mentions another channel's; one round per audience is open at a time. The project's leads answer for the librarian in a round, as for a team agent's thread nobody started.
- **Planned change:** `library`, applied in full (`docs/architecture/model/contexts/library.c4`; flows in `views.c4`). **Board:**
  `docs/architecture/event-model/library.html`. **Brief:** `docs/build/library.md`.

## Why

The user (16 Dec 2026): as CoWork grows, what's worth knowing is spread over threads, conversations and documents.
Someone should be able to ask "do you know anything about pricing and packaging?" and get "yes: the latest is this,
decided here, and it replaced that", months later. The question was whether that needs a specialised database, and
how to keep the token cost down.

[Knowledge and answers](../knowledge-and-answers/README.md) designed how this looks to people (decisions, catch-up,
answers with sources, library pages, "reads as" the asker). This idea is the part underneath that it left open: **how
the knowledge gets indexed, where it's stored, and what each answer costs.**

What's there today, from the code:

- `src/CoWork.Server/SearchProjection.cs`: an async projection into an SQLite FTS5 index of messages, agent answers
  and outcomes. A redacted or deleted message leaves the index.
- `src/CoWork.Server/Search.cs`: visibility as SQL (`Access.SeesChannel`, `Search.AgentSees`).
- `src/CoWork.Server/Mcp.cs`: `cowork_search`, `cowork_read_channel`, `cowork_resolve_thread` (an outcome with a
  title and summary), `cowork_doc_read`.
- `src/CoWork.Server/Gateway.cs`: the model gateway (chat completions and Anthropic messages). It has no embeddings
  route.
- Documents, artifacts and canvases are not in the search index.

## The three proposals

All three keep the librarian an ordinary **team agent** (made by an admin, enabled per project, a sandbox per
thread). The difference is what the server keeps for it, and so **when the reading happens**.

### A · Search when asked

No filing. The FTS5 index is extended to documents and artifacts, and gets vectors from a small embedding model that
runs in the server. The librarian does all its reasoning when someone asks, with `cowork_search` and
`cowork_read_thread`.

- Costs no model tokens to index. Always fresh. Permissions work as search's do today.
- Each answer reads raw threads (≈ 29k tokens in the prototype's example, 10–15 s). "What's the latest?" is worked
  out from dates every time, and it's a guess when nobody said "this replaces that".

### B · File it when it's finished (recommended, on top of A)

When a thread is resolved, a document version is saved or a decision is recorded, the source joins a **filing
queue**. It gets read once, and a **card** is filed: its topics, the **facts** in it with their dates and what they
replace, who decided, and pointers to the posts it came from. Cards and facts are events. The **catalogue** is a view
of them: an FTS5 index, vectors for cards, topics, and "latest first, with what was replaced" per topic.

- Who files: an agent that worked a thread files its card as it resolves (an optional part of
  `cowork_resolve_thread`). Its harness session already holds the thread, so filing costs only the card it writes.
  Everything else (people's threads, documents) goes to the librarian in a **filing round**, one harness session an
  hour working through the queue.
- An answer reads a few cards, then opens only the posts it quotes (≈ 5k tokens, ≈ 3 s).
- A card is seen only by people who see every one of its sources, as Knowledge and answers decided for library
  entries. A redacted or deleted source withdraws its card at once, and the source is refiled without it.
- Library pages (Knowledge and answers, slice 6) are written from cards, and only for topics people ask about.

### C · Map everything

A knowledge graph across all content: a model reads every chunk of every message for entities and relations, and
writes community summaries (GraphRAG), or keeps facts as edges valid over time (Graphiti). It needs a graph database
beside SQLite.

- Best at "what are the themes across everything?". Answers are quick.
- Every message is read, often several times. A summary written from #pricing and #deals together can only be shown
  to people who see both, so per-audience summaries are needed or answers fall back to edges. Rebuilding after a
  redaction is expensive.

## What it costs

From the prototype's calculator, at Lumen Labs' size (300 finished threads a week of ≈ 6k tokens each, 60 document
versions, 40 questions a day). Prices are list prices per million tokens as of Nov 2026: a small model at $0.10 in
and $0.50 out, a mid-size model at $2 and $10.

| | Small model | Mid-size model | Ten times bigger, mid-size |
|---|---|---|---|
| A · search when asked | ≈ $2.70 a month, all of it answering | ≈ $55 | ≈ $545 |
| B · file when finished | ≈ $2 ($1.50 filing, $0.60 answering) | ≈ $40 | ≈ $410 |
| C · map everything | ≈ $5.80, plus a graph database | ≈ $115 | ≈ $1,150 |

- **Reading to answer a question is what costs the money, not indexing.** With today's small models, filing a whole
  team's finished work once costs a few dollars a month. A costs more than B at every size because each answer
  re-reads raw threads.
- Agents filing their own threads (B) removes most of B's filing cost: they already hold the thread.
- A harness re-sends its own instructions each turn (10–20k tokens, mostly cached reads). It's the same under every
  proposal, and it's why answers should run in one warm harness session (Knowledge and answers, unknown 2) instead of
  a cold sandbox per question.
- Assumptions are on the prototype's cost view. They're estimates to compare the proposals with, not measurements.
  The first slice should measure them.

## The librarian is a role; the catalogue is the server's

The librarian is not only an agent: it is **responsible** for a project's catalogue, the way a lead is responsible
for a project. So the design keeps two things apart:

- **The librarian (judgement).** A role in a project: whoever holds it files what nobody filed, confirms the cards
  agents drafted, keeps the project's topic list (adds, renames, merges, splits), settles two facts that disagree (an
  ask to whoever answers for it: the project's leads), marks facts nobody has confirmed in six months, and answers
  questions. Each of these is a command (`FileCard`, `ConfirmCard`, `AddTopic`, `MergeTopics`, `ReplaceFact`,
  `FlagFact`), and the decision behind each command checks that the caller holds the role.
- **The catalogue (memory).** Not the librarian's own: events in the project's catalogue stream (`CardDrafted`,
  `CardFiled`, `FactRecorded`, `FactReplaced`, `TopicsMerged`, `CardWithdrawn`) and the views the server builds from
  them (words, vectors for cards, topics, latest facts first, who may see each card). There is no model in it. It
  can be rebuilt from its events at any time, and stays the same whichever agent holds the role.
- **Others write through the same commands, without the role:** an agent drafts its own thread's card as it resolves
  (`DraftCard`), which the librarian confirms, the way a publisher supplies draft catalogue data that a library
  finalises; a person corrects a card whose sources they can all see (`CorrectCard`).
- **Everyone reads:** any agent through `cowork_catalogue_search`, people in the Library screen, the librarian when it
  answers. Reading needs no librarian, so it costs nothing beyond the search.
- **Library off:** nothing new is filed and the topics stay as they are, but the catalogue stays searchable, and a
  redacted source still withdraws its card (an automation, not the librarian).

The catalogue and the role could be a bounded context of their own (**Library**, proposed), between Conversation and
Artifacts, which owns catalogue, card, fact, topic, filing round and the librarian role.

## Does it need a specialised database?

No, not for A or B. SQLite already has FTS5 (BM25 ranking, stemming). Cards and facts are ordinary tables built from
events. Vectors for cards and documents fit in SQLite: sqlite-vec (stable 0.1.9, March 2026; exact search, with
approximate indexes in alpha), or a plain table scanned in memory. Thousands to a few hundred thousand cards search
exactly in milliseconds. Only C needs a graph database. If CoWork ever moves to Postgres, pgvector takes the same role.

## How it fits CoWork

As an event model, for B:

| Piece | Command | Events | Views | Automation |
|---|---|---|---|---|
| Queue a source | none | `ThreadResolved`, document version saved, `DecisionRecorded` (exist or proposed elsewhere) | **filing queue** (sources not yet filed) | none |
| A filing round | `StartFilingRound` | `FilingRoundStarted` | filing queue | "every hour, when the queue isn't empty, give the librarian a filing round" (an automation, [Automations](../automations/README.md)) |
| File a card | `FileCard` (the librarian, or the agent resolving its own thread) | `CardFiled`, `FactRecorded`, `FactReplaced` in the project's catalogue stream | **catalogue** (FTS5 + vectors), **topic** (latest first, replaced below) | none |
| Correct a card | `CorrectCard` (a person who sees its sources) | `CardCorrected` | catalogue | none |
| A source goes away | none | `MessageRedacted`, `MessageDeleted`, `ChannelDeleted` | catalogue drops it | "whenever a source of a card goes away, withdraw the card and queue the source again" → `WithdrawCard` → `CardWithdrawn` |
| Ask | as Knowledge and answers: `AskQuestion` | `QuestionAsked`, `QuestionAnswered` | the answer | the librarian answers, reading as the asker |

- **Agents:** the librarian role is held by a team agent. CoWork ships one that holds it (unknown 2). Its only
  privileges are the catalogue's commands. It never changes a source.
- **Conversation:** the catalogue is a view built from Conversation's and Artifacts' events. New tools for every agent:
  `cowork_catalogue_search`, `cowork_topic_facts`. `cowork_read_thread` gets an `around` to read only quoted posts.
- **Runners:** filing rounds and answers are harness sessions like any other, so the server never runs a model
  loop. Vectors come from a local embedding model in the server (no tokens, no vendor), not through the gateway.
- **Architecture:** a catalogue stream per project, the catalogue view and the filing automation are changes to the
  model. The planned change (`docs/architecture/model/proposals/`) comes once the user picks a direction.
- **What changes for existing data:** nothing is rewritten. The catalogue starts empty. A one-off backfill could queue
  the last 90 days of resolved threads (at the small model, a few dollars).

## New words

None of these is settled until the user agrees.

- **librarian** (proposed): the role of keeping a project's catalogue (filing, classifying, settling, weeding) and
  answering from it, held by one team agent per project. CoWork's built-in team agent `@librarian` holds it unless a
  lead gives it to another. Earlier ideas called the agent scribe (unknown 6).
- **Library** (proposed): a bounded context owning the catalogue and the librarian role.
- **catalogue** (proposed): a project's index of what was filed: cards, facts and topics. Not "index", which is
  search's.
- **card** (proposed): what gets filed about one source (a thread, a document version, a decision): topics, facts,
  who, and pointers to its posts.
- **fact** (proposed): one dated statement on a card ("Team is €12 a seat from 1 Oct"), which a later fact can
  **replace**. Not "claim", which Identity uses for OIDC claims.
- **topic** (proposed, from scribe and the library): what cards are grouped under, across channels.
- **filing round** (proposed): one harness session in which the librarian files what's queued.

## Unknowns

1. **Which proposal, and in what order.** (a) A now, B on top, C parked (recommended: A is mostly built; B adds
   events, a queue and two tools; C waits for a question only a graph can answer); (b) A only (cheapest to build;
   answers stay slow and guess what replaced what); (c) C straight away (a graph database, every message read,
   summaries that are hard to keep within who may see what).
2. **How the librarian comes with CoWork.** (a) a role in each project's library, held by the built-in team agent
   unless a lead gives it to another team agent (recommended: one keeper per catalogue, your own harness possible, and
   permissions name the role, not an agent); (b) a built-in agent that is the librarian (simplest; the job can't go to
   your own agent, and replacing it means migrating the catalogue's permissions); (c) a preset to make librarian
   agents from (several per project would classify the same things differently; CoWork has no agent templates, since
   "template" means a sandbox template).
3. **Who files the cards.** (a) the agent that worked a thread, as it resolves, and the librarian in hourly filing
   rounds for everything else (recommended: agent threads cost almost nothing to file); (b) only the librarian, in
   rounds (consistent cards, reads agent threads twice); (c) the server, one model call per source without a harness
   (cheapest, but not an agent, and a model call in the server).
4. **Vectors.** (a) a small local embedding model in the server, for cards and documents only (recommended: no
   tokens, no vendor, about 300 MB of memory, e.g. EmbeddingGemma); (b) none at first, and measure what words miss
   (the librarian tries other words itself); (c) the model provider's embeddings through a new gateway route (better
   vectors; not every provider has one).
5. **What gets filed.** (a) resolved threads, document versions and decisions (recommended); (b) also a daily digest
   of each busy channel; (c) also outside sources through connections. That means copying their content and
   permissions, which Knowledge and answers recommends querying live instead.
6. **The agent's name.** (a) librarian (recommended: what it does); (b) scribe (the earlier ideas' name).

## What it would take

Thin slices, in order, each with its demo sentence (assuming unknown 1 (a)):

1. **More in the index** (Conversation, Artifacts): document versions and artifacts in search; `around` on
   `cowork_read_thread`. *"Sam's search for 'packaging' finds the v3 document, not only the thread about it."* No model.
2. **Cards from agents' threads** (Agents, Conversation): `cowork_resolve_thread` takes topics and facts; `CardFiled`,
   `FactRecorded`, `FactReplaced`; the catalogue view and `cowork_catalogue_search`. *"fixer resolves a thread and its
   card appears under 'Upgrades'."*
3. **The librarian and filing rounds** (Agents, Automations): the built-in team agent, the filing queue, the hourly
   round. *"Rosa's people-only thread about pricing is filed by 15:00 and replaces the June fact."*
4. **Answers from the catalogue** (Agents, Runners): the librarian answers from cards, reading as the asker (Knowledge
   and answers, slice 3). *"Sam asks for the latest on pricing and gets it in 3 seconds, with what it replaced."*
5. **Withdraw and correct** (Conversation): redaction withdraws and refiles; people correct cards. *"Alex redacts a
   post and the fact that came only from it is gone from the catalogue within a second."*
6. **Vectors for cards** (Conversation): the local embedding model, hybrid search over cards. *"'seat price' finds the
   pricing cards."*

## Where it came from

- The user, 16 Dec 2026 (this session): a library agent that categorises and indexes knowledge across threads, and
  answers "the last time we spoke about this, this was the most up-to-date information".
- [Knowledge and answers](../knowledge-and-answers/README.md) and [scribe and the library](../scribe-and-the-library/README.md).
- Research (as of 16 Dec 2026):
  - Anthropic, Contextual Retrieval (Sept 2024): adding a 50–100 token context to each chunk before BM25 and embedding
    cut failed retrievals by 49%, and by 67% with reranking. Writing those contexts cost about $1.02 per million
    document tokens with prompt caching. <https://www.anthropic.com/research/contextual-retrieval>
  - Microsoft Research, LazyGraphRAG (Nov 2024): skips model calls when indexing (noun phrases and graph statistics),
    so indexing costs the same as vector RAG and 0.1% of full GraphRAG, with the model work moved to query time.
    Secondary write-ups: <https://www.shunyalabs.ai/blog/blog-graphrag-vs-vector-rag-cost>,
    <https://particula.tech/blog/lazygraphrag-700x-cheaper-graphrag-knowledge-graphs>
  - Zep's Graphiti: a bi-temporal knowledge graph in which a new fact that contradicts an edge sets the old edge's
    `invalid_at`. Nothing is deleted, and "current truth" is the edges with no `invalid_at`. B's facts that replace
    facts borrow this, in SQLite tables instead of a graph database.
    <https://github.com/getzep/graphiti>, <https://help.getzep.com/graphiti/getting-started/overview>
  - Claude Code dropped its early RAG and local vector index for agentic search (grep, glob, read), citing quality,
    staleness, security and simplicity (Boris Cherny, Feb 2026: <https://x.com/bcherny/status/2017824286489383315>).
    A's answering is that approach. It works for code, which is small and exact; months of conversation are larger and
    vaguer, which is what B's cards are for.
  - sqlite-vec: stable 0.1.9 (31 Mar 2026), exact search; approximate indexes (DiskANN) in 0.1.10 alpha.
    <https://github.com/asg017/sqlite-vec/releases>
  - EmbeddingGemma (Google, Sept 2025): a 308M-parameter open embedding model, the best-ranked under 500M on MTEB,
    runs on CPU with ONNX Runtime, and its vectors can be shortened from 768 dimensions.
    <https://developers.googleblog.com/en/introducing-embeddinggemma/>
  - Embedding through a provider: about $0.02 per million tokens (OpenAI text-embedding-3-small, Nov 2026).
    <https://embeddingcost.com/openai>
  - Model list prices per million tokens (Nov 2026): Claude Haiku 5.5 $0.10 in / $0.50 out, Sonnet 5.5 $2 / $10, Opus
    5.5 $4 / $20; batch requests half price.

## History

- 2026-12-16 · prototype · written up with its clickable prototype, from the user's question about a library agent.
- 2026-12-16 · prototype · the librarian as a role, apart from the catalogue the server keeps (the user asked how the
  two relate), and how the role comes with CoWork.
- 2026-12-16 · agreed · all six recommendations, and Library as a bounded context; words settled, planned change and board drawn.
