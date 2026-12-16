-- Library (docs/build/library.md, slice 6): withdraw and correct cards, and flag facts nobody has touched in six months.

-- Card sources: Library's INLINE view of each card's sources and the posts its facts cite (CardSources), so a removal is seen in the commit
-- that removes it. It is Withdraw on removal's to-do (`due`: a source went away and the card isn't withdrawn yet), the catalogue's reads leave
-- out a card with a withdrawal due, and Correct card and Flag fact decide from it.
CREATE TABLE library_cards (
  card_id TEXT PRIMARY KEY,                    -- card-…
  project_id INTEGER NOT NULL,
  source_kind TEXT NOT NULL,                   -- thread
  thread_id INTEGER NOT NULL,                  -- the source thread's root post
  channel_id INTEGER NOT NULL,
  topics TEXT NOT NULL DEFAULT '[]',           -- JSON array of the card's topic names, as the catalogue keeps them
  withdrawn INTEGER NOT NULL DEFAULT 0,
  due TEXT,                                    -- why its withdrawal is due: redacted, deleted, channel deleted
  due_post INTEGER,                            -- the post that went away, when one did
  due_position INTEGER                         -- the event that removed it
);
CREATE INDEX library_cards_thread ON library_cards(thread_id);
CREATE INDEX library_cards_channel ON library_cards(channel_id);
CREATE INDEX library_cards_due ON library_cards(due) WHERE due IS NOT NULL;

-- A card's facts: which are still on it, when someone last touched each (recorded or corrected; confirmed and replaced with slice 4) and
-- whether it is flagged as possibly out of date.
CREATE TABLE library_facts (
  fact_id TEXT PRIMARY KEY,                    -- fact-…
  card_id TEXT NOT NULL,
  touched_at INTEGER NOT NULL,
  flagged INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX library_facts_card ON library_facts(card_id);
CREATE INDEX library_facts_touched ON library_facts(touched_at) WHERE flagged = 0;

-- The posts each fact came from.
CREATE TABLE library_fact_posts (
  post_id INTEGER NOT NULL,
  fact_id TEXT NOT NULL,
  card_id TEXT NOT NULL,
  PRIMARY KEY (post_id, fact_id)
);
CREATE INDEX library_fact_posts_fact ON library_fact_posts(fact_id);

-- The catalogue (async): who last corrected a card, and which facts are flagged.
ALTER TABLE catalogue_cards ADD COLUMN corrected_by INTEGER;
ALTER TABLE catalogue_cards ADD COLUMN corrected_at INTEGER;
ALTER TABLE catalogue_facts ADD COLUMN flagged INTEGER NOT NULL DEFAULT 0;

-- Cards withdrawn because a source went away, for the Library screen's banner: what went away, where, when, and how many of its facts came only
-- from that post. Seen, like a card, only by someone who sees the source's channel. No fact's words are kept.
CREATE TABLE catalogue_withdrawals (
  card_id TEXT PRIMARY KEY,
  project_id INTEGER NOT NULL,
  thread_id INTEGER NOT NULL,
  channel_id INTEGER NOT NULL,
  why TEXT NOT NULL,                           -- redacted, deleted, channel deleted
  post_id INTEGER,
  facts INTEGER NOT NULL,                      -- the facts the card had
  facts_only INTEGER NOT NULL,                 -- of them, those that came only from the post
  withdrawn_at INTEGER NOT NULL,
  position INTEGER NOT NULL
);
CREATE INDEX catalogue_withdrawals_project ON catalogue_withdrawals(project_id, withdrawn_at);
