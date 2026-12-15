-- Forum channels (ideas/everyday-conversation, slice 11): a channel of posts, each its own thread with at least one tag from the forum's list;
-- an agent may answer every new post first. A tag is a label on the post's thread (key 'tag'), the first labels of thread-states-and-labels.
ALTER TABLE channels ADD COLUMN forum_tags TEXT;          -- JSON array of the forum's tags
ALTER TABLE channels ADD COLUMN answered_by INTEGER;      -- the agent that answers every new post first, if any
CREATE TABLE thread_labels (
  thread_id INTEGER NOT NULL,
  key TEXT NOT NULL,
  value TEXT NOT NULL,
  set_by INTEGER,
  set_at INTEGER NOT NULL,
  PRIMARY KEY (thread_id, key, value)
);
