-- Scheduled messages (ideas/everyday-conversation, slice 8): a message its author wants sent later, from their person-{id} stream. "Send what's
-- due" sends it as them when its time comes (with its own client id, so it is never sent twice), or says why it couldn't.
CREATE TABLE scheduled_messages (
  id TEXT PRIMARY KEY,
  author_id INTEGER NOT NULL,
  channel_id INTEGER NOT NULL,
  thread_id INTEGER,
  body TEXT NOT NULL,
  send_at INTEGER NOT NULL,
  client_id TEXT NOT NULL,
  state TEXT NOT NULL DEFAULT 'waiting',   -- waiting | sent | not-sent | cancelled
  post_id INTEGER,
  why TEXT,
  created_at INTEGER NOT NULL
);
CREATE INDEX scheduled_by_state ON scheduled_messages(state, send_at);
CREATE INDEX scheduled_by_author ON scheduled_messages(author_id, state);
