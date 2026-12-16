-- Library (docs/build/library.md, slice 3): cards from agents' own threads. The Catalogue is an ASYNC projection (CatalogueProjection) of the
-- library-{project} streams' CardDrafted and FactRecorded: checkpointed, rebuildable from zero, never a source of truth. A new projection starts
-- at position 0, so an upgraded server fills it by itself.

-- One row per card. `n` is the full-text row's rowid; `id` is the card's id in its events (card-…).
CREATE TABLE catalogue_cards (
  n INTEGER PRIMARY KEY AUTOINCREMENT,
  id TEXT NOT NULL UNIQUE,
  project_id INTEGER NOT NULL,
  drafted_by INTEGER NOT NULL,                 -- the agent that drafted it as it resolved its thread
  drafted_at INTEGER NOT NULL,
  confirmed INTEGER NOT NULL DEFAULT 0,        -- the librarian confirms a draft (slice 4); every card is unconfirmed until then
  position INTEGER NOT NULL                    -- the event that drafted it
);
CREATE INDEX catalogue_cards_project ON catalogue_cards(project_id);

-- What each card was written from. A card is seen only by someone who sees every one of its sources' channels.
CREATE TABLE catalogue_sources (
  card_n INTEGER NOT NULL,
  kind TEXT NOT NULL,                          -- thread (a resolved thread; document and artifact versions in slice 4)
  ref_id INTEGER NOT NULL,                     -- thread: its root post's id
  channel_id INTEGER NOT NULL,
  PRIMARY KEY (card_n, kind, ref_id)
);
CREATE INDEX catalogue_sources_channel ON catalogue_sources(channel_id);

-- A project's topics as the drafts name them: trimmed, compared without case (`key` is the lower-cased name), shown as first given.
CREATE TABLE catalogue_topics (
  project_id INTEGER NOT NULL,
  key TEXT NOT NULL,
  name TEXT NOT NULL,
  PRIMARY KEY (project_id, key)
);
CREATE TABLE catalogue_card_topics (
  card_n INTEGER NOT NULL,
  project_id INTEGER NOT NULL,
  key TEXT NOT NULL,
  ord INTEGER NOT NULL,                        -- in the order the draft gave them
  PRIMARY KEY (card_n, key)
);
CREATE INDEX catalogue_card_topics_topic ON catalogue_card_topics(project_id, key);

-- One dated statement on a card, and the posts it came from.
CREATE TABLE catalogue_facts (
  id TEXT PRIMARY KEY,                         -- fact-…
  card_n INTEGER NOT NULL,
  text TEXT NOT NULL,
  holds_from TEXT,                             -- yyyy-mm-dd, when the draft said
  posts TEXT NOT NULL DEFAULT '[]',            -- JSON array of post ids
  recorded_at INTEGER NOT NULL,
  position INTEGER NOT NULL
);
CREATE INDEX catalogue_facts_card ON catalogue_facts(card_n);

-- A thread's title as Conversation's events give it (ThreadResolved's outcome title, unless ThreadRenamed named it), so a card is found and
-- shown by its source's title without reading Conversation's tables. Kept for every resolved or named thread: a card may come later.
CREATE TABLE catalogue_titles (
  thread_id INTEGER PRIMARY KEY,
  title TEXT NOT NULL,
  named INTEGER NOT NULL DEFAULT 0             -- someone named it: an outcome no longer renames it
);

-- The words: rowid = catalogue_cards.n. The source's title and the topics rank above the facts (bm25 weights in Catalogue).
CREATE VIRTUAL TABLE catalogue_fts USING fts5(title, topics, facts, tokenize = 'porter unicode61');
