-- Later and pins (ideas/everyday-conversation, slice 5). Saved messages and reminders are one person's own (their person-{id} stream); a pin
-- is the channel's (its channel-{id} stream). A reminder is due once due_at has passed: that is read from the clock, never recorded.
CREATE TABLE saved_posts (
  person_id INTEGER NOT NULL,
  post_id INTEGER NOT NULL,
  saved_at INTEGER NOT NULL,
  PRIMARY KEY (person_id, post_id)
);
CREATE TABLE reminders (
  id TEXT PRIMARY KEY,                 -- the reminder's own id, given by whoever set it
  person_id INTEGER NOT NULL,          -- whom it reminds
  post_id INTEGER NOT NULL,            -- what it brings back
  due_at INTEGER NOT NULL,
  set_by INTEGER NOT NULL,             -- the person, or an agent they gave work to (slice 9)
  note TEXT,
  state TEXT NOT NULL DEFAULT 'open',  -- open | done | cancelled
  created_at INTEGER NOT NULL
);
CREATE INDEX reminders_by_person ON reminders(person_id, state, due_at);
CREATE TABLE pins (
  channel_id INTEGER NOT NULL,
  post_id INTEGER NOT NULL,
  pinned_by INTEGER NOT NULL,
  pinned_at INTEGER NOT NULL,
  PRIMARY KEY (post_id)
);
CREATE INDEX pins_by_channel ON pins(channel_id, pinned_at);
