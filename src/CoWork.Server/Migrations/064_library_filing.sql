-- Library (docs/build/library.md, slices 4 and 5): the librarian files and confirms cards, keeps topics, and links what replaces what.

-- Library's own views, inline (LibraryProjection with FilingQueue), filled at start-up by replaying the log through them once (Program.cs).

-- The filing queue: per project, the finished sources whose library was on when they finished. One row per source (a thread, a document's
-- named version, an artifact's version), which stays once it's handled, so a source is filed once. Waiting rows are the queue.
CREATE TABLE filing_queue (
  project_id INTEGER NOT NULL,
  kind TEXT NOT NULL,                  -- thread | document | artifact
  ref_id INTEGER NOT NULL,             -- thread: its root post; document: its canvas; artifact: the artifact
  version INTEGER NOT NULL DEFAULT 0,  -- document: the named version's number; artifact: its version; thread: 0
  channel_id INTEGER NOT NULL,
  thread_id INTEGER NOT NULL,          -- the thread it's in (a thread: itself)
  title TEXT NOT NULL,
  name TEXT,                           -- document: the version's name
  how TEXT NOT NULL,                   -- resolved | archived | named | published
  finished_by INTEGER,                 -- who resolved, archived, named or published it
  finished_at INTEGER NOT NULL,
  card_id TEXT,                        -- the draft an agent made of it (to confirm), or the card filed about it
  drafted_by INTEGER,                  -- the agent that drafted card_id
  state TEXT NOT NULL DEFAULT 'waiting', -- waiting | filed | confirmed | skipped
  done_by INTEGER,
  done_at INTEGER,
  why TEXT,                            -- skipped: why
  position INTEGER NOT NULL,
  PRIMARY KEY (project_id, kind, ref_id, version)
);
CREATE INDEX filing_queue_state ON filing_queue(project_id, state);
CREATE INDEX filing_queue_card ON filing_queue(card_id);

-- What Library's commands decide from: each project's facts (which card, from which channel, and what replaced it) and topics (compared
-- without case; `added`: a topic the librarian added, kept even with no cards).
CREATE TABLE library_facts (
  id TEXT PRIMARY KEY,
  project_id INTEGER NOT NULL,
  card_id TEXT NOT NULL,
  channel_id INTEGER NOT NULL,
  replaced_by TEXT
);
CREATE INDEX library_facts_card ON library_facts(card_id);
CREATE TABLE library_topics (
  project_id INTEGER NOT NULL,
  key TEXT NOT NULL,
  name TEXT NOT NULL,
  added INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY (project_id, key)
);
-- Each topic change the librarian made, for the project's leads: added, renamed, merged.
CREATE TABLE library_topic_changes (
  position INTEGER PRIMARY KEY,
  project_id INTEGER NOT NULL,
  kind TEXT NOT NULL,                  -- added | renamed | merged
  topics TEXT NOT NULL,                -- JSON: the topic added, the old name, or the topics merged away
  into_topic TEXT,                     -- renamed: the new name; merged: the topic they went into
  changed_by INTEGER,
  at INTEGER NOT NULL
);
CREATE INDEX library_topic_changes_project ON library_topic_changes(project_id);

-- The Catalogue (async; CatalogueProjection): cards the librarian filed, not only drafts; confirmed cards; sources that are documents and
-- artifacts; and what replaced each fact.
ALTER TABLE catalogue_cards ADD COLUMN how TEXT NOT NULL DEFAULT 'drafted';     -- drafted (by an agent, as it resolved) | filed (by the librarian)
ALTER TABLE catalogue_cards ADD COLUMN source_at INTEGER;                        -- when its source finished (resolved, named, published); drafts: drafted_at
ALTER TABLE catalogue_cards ADD COLUMN confirmed_by INTEGER;
ALTER TABLE catalogue_sources ADD COLUMN thread_id INTEGER;                      -- the thread it's in (a thread: itself)
ALTER TABLE catalogue_sources ADD COLUMN version INTEGER;                        -- a document's named version, an artifact's version
ALTER TABLE catalogue_sources ADD COLUMN title TEXT;                             -- as filed, for a source with no outcome title
UPDATE catalogue_sources SET thread_id = ref_id WHERE kind = 'thread';
ALTER TABLE catalogue_facts ADD COLUMN replaced_by TEXT;                         -- the fact that replaced it
ALTER TABLE catalogue_facts ADD COLUMN replaced_at INTEGER;                      -- when the replacing fact's source finished
