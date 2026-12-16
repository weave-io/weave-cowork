-- Side conversations, slice 4 (docs/build/side-conversations.md): new since it last read. What each side conversation's agent read of the thread
-- it's about, built inline by SideReadProjection from ThreadReadByAgent (in the side conversation's own stream, thread-{side}). One row per read
-- that went further than the last; the wrap counts new-replies from the latest, and the side conversation shows a line for each.
-- New events only: no server has ThreadReadByAgent before this, so nothing is replayed.
CREATE TABLE side_reads (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  thread_id INTEGER NOT NULL,        -- the side conversation's own thread (in the person's direct message)
  agent_id INTEGER NOT NULL,
  read_thread_id INTEGER NOT NULL,   -- the thread it's about, which it read
  up_to INTEGER NOT NULL,            -- the last post of that thread it has read
  posts INTEGER NOT NULL,            -- how many posts it read that it hadn't before
  first INTEGER NOT NULL,            -- 1: its first read of the thread
  read_at INTEGER NOT NULL
);
CREATE INDEX side_reads_by_thread ON side_reads(thread_id, id);
