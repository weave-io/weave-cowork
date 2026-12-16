# Build brief: the library

**Status:** built (16 December 2026): slice 1 (#236), slice 2 (#238), slice 3 (#250), slices 4 and 5 with the filing rounds (#262; slice 5 folded into 4), slice 6 (#260) and slice 7 (#264).

[ideas/library-catalogue](../../ideas/library-catalogue/README.md), which the user agreed on 16 December 2026 ("I agree
with your recommendations", and Library as a bounded context of its own). That takes every recommendation in the
idea's unknowns, listed below.

- **Prototype:** [mockups/cowork/library-catalogue.html](../../mockups/cowork/library-catalogue.html), proposal B. Build
  what it shows, and nothing more. It uses invented data; the real pages show the server's.
- **Planned change:** `library`, applied in full with slices 4 and 5 (#262): the context is `docs/architecture/model/contexts/library.c4`,
  its flows are in `views.c4`. **Board:** `docs/architecture/event-model/library.html`.
- **Words:** AGENTS.md, "Library words". Code lives in `src/CoWork.Server/Library/`, tests by context and unit
  (`tests/…/Library/`).

**The demo sentence:** Rosa resolves "Packaging v3 sign-off" in #pricing; by the next filing round its card is in
Growth's library and €12 replaces €10. Sam asks @librarian in #checkout-app what the latest on pricing is, and it
answers in seconds from the catalogue, with what the price replaced and where it was decided. Alex redacts a post and
its card is withdrawn at once.

## The decisions (16 December 2026)

1. **A, then B on top; C parked.** Search gets documents and artifacts first. Finished work is then filed once as
   cards with dated facts and what they replace. No knowledge graph.
2. **The librarian is a role** in each project's library, held by the built-in team agent `@librarian` unless a lead
   gives it to another team agent. Only the role holder files, confirms, keeps topics and settles facts. The library is
   off until a lead turns it on.
3. **An agent drafts its own thread's card** as it resolves (`cowork_resolve_thread`); the librarian confirms it and
   files everything else in hourly **filing rounds** (one harness session per round).
4. **Vectors** for cards and document versions only, from a small embedding model run in the server (ONNX Runtime):
   no tokens, no vendor.
5. **Filed:** resolved threads, named document versions and artifact versions. Decisions once Knowledge and answers
   builds them.
6. **The agent is called librarian.**
7. **Where filing rounds run** (decided 16 December 2026, asked during slice 4): one round per audience, so nothing leaks between audiences. A
project's **public channels** share a round, every hour while their sources wait and none is open: Give work to the role holder, in a
round thread in the project's **library channel** (a channel of its own kind, not in the sidebar, shown on the Library screen's Filing tab
and readable by the project's members). Each **private channel** the librarian was added to gets its own round, inside that channel, only
in an hour when it has something waiting, so exactly its members see it. A round files only its own sources and never mentions another
channel's; one round per audience is open at a time. The project's leads answer for the librarian in a round, as for a team agent's
thread nobody started.

Rules from the design that hold in every slice:

- The catalogue is events in `library-{project}` and views built from them, with no model in it. It never stores a
  copy of anything a source no longer says.
- A card is seen only by people who see every one of its sources; agents' tools apply the same rule.
- A source that goes away (redacted, deleted, its channel deleted) withdraws its card at once, library on or off.
- The librarian never changes a source. It files, confirms, keeps topics, flags and suggests.

## Pull requests, in order

Each is one logical piece, with its tests, CI green, a live check and screenshots of the real app (dark and light,
desktop and phone), as AGENTS.md says. Screenshots go in `docs/screens/library/`.

1. **Documents and artifacts in search.** Built in #236. Sam's search for "packaging" finds the v3 document, not only the thread about
   it. No model, no Library context yet.
   - `SearchProjection` indexes a document by its title and its latest named version's text (`DocumentVersionNamed`;
     a newer version's words replace the older's) and an artifact by the title and path of its latest version that
     isn't redacted (worked out again on `ArtifactPublished` and `ArtifactRedacted`), as the kinds `document` and
     `artifact`, visible as their channel is; with every version redacted, an artifact leaves the index. An artifact's
     file contents aren't in its events, so they aren't searched: a document artifact's text comes through its
     document's named versions.
   - `cowork_read_channel` takes `around: [postId, …]` (with `threadId`) to read only those posts and their neighbours.
   - The search page shows "Documents · n" between Outcomes and Threads; a hit opens its thread with the document or
     artifact open. `cowork_search` lists them too. (`DatabaseUpgradeTests` doesn't compare search answers.)
2. **The Library context, the role and the built-in librarian.** Rosa, a lead, turns Growth's library on; @librarian
   holds the role. **Built** (#238): only a project's leads change its library (an admin who doesn't lead it can't); turning
   it on gives the role to the built-in librarian and enables it in the project, or is refused ("An admin sets up the
   librarian first") when the server has none and the lead names no other team agent; a holder taken out of the project
   or removed leaves the role vacant.
   - `LibraryTurnedOn`, `LibraryTurnedOff`, `LibrarianRoleGiven` in `library-{project}`; Project settings › Library.
   - The built-in team agent `librarian`, made once, its instructions CoWork's (editable), its model an admin's choice.
   - Apply `library` (the context), `role`, `builtInLibrarian` and the settings screen to the model.
3. **Cards from agents' own threads.** Built in #250. fixer resolves "Upgrade screen copy", and its card shows under Upgrades,
   marked unconfirmed.
   - `cowork_resolve_thread` takes optional topics and facts; it sends Draft card beside the outcome (a refused draft
     never stops the thread resolving).
   - `CardDrafted`, `FactRecorded`; the Catalogue view (FTS5, the card's sources, the all-sources rule);
     `cowork_catalogue_search`; the Library screen's topic list and cards.
   - **Built** (#250): `cowork_resolve_thread`'s optional `card: { topics, facts: [{ text, holdsFrom?, posts? }] }` sends Draft card
     (`Cards.Decide`) after the outcome, in its own append. Refused (the answer says why, and the thread is resolved all the same) unless the
     agent takes part in the thread and the channel's project has its library on, and with no topic or no fact. Topics are trimmed, their
     spaces collapsed, compared without case, at most 5; facts at most 20; a `holdsFrom` that isn't yyyy-mm-dd and posts outside the thread
     are left out, and the answer says so. `CardDrafted { cardId, projectId, source: { kind: "thread", threadId, channelId }, topics, agentId }`
     and `FactRecorded { factId, cardId, projectId, text, holdsFrom, posts }` in `library-{project}`. The Catalogue (`catalogue`, an async
     projection) reads the thread's title and channel name as they are now. The sidebar shows Library for each project whose library is on
     (the bootstrap's `libraries`); with the library off, the screen still shows what was filed and says nothing new is.
4. **Filing rounds.** Rosa's people-only thread about pricing is filed by the next round, and €12 replaces €10.
   - Filing queue (inline), Filing rounds (hourly, one Give work to the role holder per round, its thread in the
     project's library), File card, Confirm card, topics (Add, Rename, Merge), `FactReplaced`, Topic facts,
     `cowork_file_card`, `cowork_confirm_card`, `cowork_topics`, `cowork_topic_facts`; the topic page (latest first,
     replaced below).
   - Live check with a real harness: a round files two sources and confirms one draft.
   - **Built** (#262, with slice 5 folded in). The **filing queue** is
     inline (`FilingQueue.cs`, kept by `LibraryProjection`): per project whose library was on when they finished, a resolved thread
     (`ThreadResolved`), a thread **archived** without being resolved (`ThreadArchived`, as the thread-lifecycle board says: a person
     can't resolve a thread without an agent), a draft to confirm (`CardDrafted` takes its thread's place), a document's named version
     and an artifact's version (the newest waits; a document's own artifact version waits as the document). A row stays once handled,
     so a source is filed once; `FilingQueue.WaitAgain` is slice 6's seam for `CardWithdrawn`, and `ProjectsWaiting()` the rounds'
     to-do. The role holder's **File card**, **Confirm card** and **Skip source** (`Filing.cs`) and **Add**, **Rename**, **Merge
     topics** (`LibraryTopics.cs`) are decided against Project libraries (holds the role, library on), the queue, and the facts and
     topics kept beside it; a source or a replaced fact outside the holder's boundary is refused, a draft can't be skipped, a fact is
     replaced once. Events: `CardFiled { cardId, projectId, source: { kind, threadId | canvasId | artifactId, version, threadId,
     channelId, title, at }, topics, agentId }`, `CardConfirmed { cardId, projectId, topics, agentId }`, `FactRecorded` (slice 3's),
     `FactReplaced { projectId, factId, replaces, cardId, agentId }`, `SourceSkipped { projectId, source, why, agentId }`,
     `TopicAdded { projectId, topic, agentId }`, `TopicRenamed { projectId, topic, to, agentId }`, `TopicsMerged { projectId, topics,
     into, agentId }`. The catalogue marks cards drafted or filed and confirmed, and keeps what replaced each fact; **Topic facts**
     (`Catalogue.FactsOf`) give the facts in force newest first, each with what it replaced. Tools: `cowork_filing_queue`,
     `cowork_file_card`, `cowork_confirm_card`, `cowork_skip_source`, `cowork_topics` (the holder; anyone else is told who holds the
     role) and `cowork_topic_facts` (any agent). The Library screen's topic page has **Latest, newest first** above the cards, and a
     **Filing** tab (what waits, each line only to people who see its source; the rounds each person may see; topic changes for leads).
   - **Joined to slice 6** (#262, and the follow-up that connected the seams): Card sources takes CardFiled, so a filed card goes when a post its facts
     cite is redacted or deleted, or the artifact version it's about is redacted (ArtifactRedacted), as a drafted card does. `CardWithdrawn`
     says `sourceGone` when the source itself went away (its channel, a thread's opening post, the artifact version); otherwise its source waits
     in the filing queue again, and the banner says "refiled" once it's filed again. Confirming a card or replacing a fact touches its facts, so
     they aren't flagged as stale, and confirming takes a flag off; a replaced fact is never flagged.
   - **Filing rounds** (decision 7): `FilingRoundTimer` works through `FilingRounds.Due` (each audience with sources waiting, no round open,
     none started within the hour; `COWORK_FILING_ROUND_SECONDS` for live checks). Start filing round makes the project's library channel
     (`ChannelCreated`, kind `library`) and the library's member row (`LibraryChannelOpened { projectId, channelId, memberId, name }`) the
     first time; the library posts the round's opening (in the library channel, or in the private channel) and opens its thread, and
     `FilingRoundStarted { projectId, threadId, channelId, audience, sources, agentId }` records it. Then Agents' Give work, for the project
     (`ForTheProject`: no person), to the holder; in a thread the library started, the leads answer at once. In a round's thread the
     librarian's tools read and file only its audience's (`RoundScope`). A round is open until its first turn ends or its thread is resolved
     or archived.
5. **Answers from the catalogue.** Built with slice 4 (#262): the librarian's instructions and `cowork_topic_facts`. Sam asks @librarian for the latest on pricing and gets it in seconds, with what it
   replaced and where it was decided.
   - The librarian's instructions: catalogue first, open only the posts it quotes. Answers read only what the asker may
     see (Knowledge and answers' "reads as"; until that is built, the librarian's own boundary and the all-sources
     rule).
6. **Withdraw and correct.** Alex redacts a post and the fact that came only from it is gone within a second.
   - Withdraw on removal (automation), `CardWithdrawn`, back into the queue; Correct card for people who see every
     source; flag facts nobody has confirmed in six months.
   - **Built** (#260): **Card sources**, an inline view (`library_cards`, `library_facts`, `library_fact_posts`), marks a card's withdrawal due in
     the commit that removes a source: `MessageRedacted` or `MessageDeleted` of a post a fact cites or of the thread's opening post, or
     `ChannelDeleted` of its channel. From that commit the catalogue's reads leave the card out, so no screen or tool reads it again even before
     the async catalogue catches up. **Withdraw on removal** (a background service woken by those events, every 5 s besides; library on or off)
     sends Withdraw card: `CardWithdrawn { cardId, projectId, why, postId, source, removedFacts }` (`removedFacts`: those that came only from what
     went away). The catalogue drops the card, its facts and words, keeping for the Library screen's banner only where, when, why and how many
     facts (`catalogue_withdrawals`; shown for a week to people who see the channel). A redaction also rewrites the words of every fact that
     cited the post in `FactRecorded` and `CardCorrected`, as Conversation rewrites the post's own; Draft card leaves out posts already deleted or
     redacted. **Back into the queue** waits for slice 4's filing queue, which reads `CardWithdrawn`'s `source`. Artifact and document sources
     come with slice 4's File card; today every card's source is a thread.
   - **Correct card**: `POST /api/projects/{id}/library/cards/{cardId}/corrections` with `{ facts: [{ factId, text?, holdsFrom?, remove? }],
     removeTopics }`. A person (never an agent: 403) who sees every source (else 403); a card keeps a fact and a topic (400); a withdrawn card
     can't be corrected (409); library on or off. `CardCorrected { cardId, projectId, facts, topicsRemoved }`, its actor the person; the card says
     "corrected by Rosa" on the screen and in `cowork_catalogue_search`.
   - **Flag stale facts**: every hour by the server's `TimeProvider`, a fact on a card that isn't withdrawn and that nobody has confirmed,
     corrected or replaced in six months is flagged (`FactFlagged { factId, cardId, projectId, untouchedSince }`), library on or off; a
     correction takes the flag off. The card and `cowork_catalogue_search` say "possibly out of date". Confirmed and replaced (slice 4) will
     touch the fact too: they update `library_facts.touched_at`.
7. **Vectors for cards.** "seat price" finds the pricing cards. **Built** (#264).
   - A small embedding model run in the server for cards and document versions; hybrid ranking with FTS5. Measure the
     memory it takes and say so in the pull request.
   - **Built** (#264): bge-small-en-v1.5 (BAAI, MIT, not gated; 384 dimensions), int8 ONNX (34 MB) in ONNX Runtime on the CPU, one
     thread, behind `IEmbedder`; its tokenizer (`WordPiece`) is .NET, checked against the model's own tokenizer's ids. Its two files are
     pinned by SHA-256 (`EmbeddingModel.cs`): the image fetches them at build (`/app/models`); any other server fetches them once at start
     into `{data}/models` (`COWORK_LIBRARY__MODELS` another folder, `COWORK_LIBRARY__MODELURL` a mirror), never at query time or in a
     sandbox. `COWORK_LIBRARY__VECTORS=off`, a fetch that fails or a file that doesn't match: search is by words alone, as before.
   - Vectors are views, not events: `catalogue_vectors` (a card's title, topics and facts; emptied with the catalogue on a rebuild, dropped by
     triggers whenever a card's facts, topics or title change, gone with the card) and `search_vectors` (a document's title and latest named
     version, dropped by a newer one). The vectoriser (`VectorFiller`) makes what's missing after the projections, outside their
     transactions, and keeps a vector only if its item still says what it was made from.
   - `cowork_catalogue_search`, `cowork_search`'s documents and the search page's Documents group fuse the words' ranking with the
     vectors' (reciprocal rank fusion); a vector is compared only among what the caller may see, and counts only at a cosine of 0.56 or
     more. The Library screen has no search, so it doesn't change.

With the last slice built (#262), the diff was empty: its flows moved to `views.c4`, `proposals/library.c4` was deleted, and
the board and the idea say built.
