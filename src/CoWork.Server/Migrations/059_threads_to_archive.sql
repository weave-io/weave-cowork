-- The archive timers (thread archive, slice 4, 16 December 2026). Threads to archive is Conversation's view of when each thread was done and when
-- it last had a post (from ThreadStarted, MessagePosted, AgentReplied, ThreadResolved, ThreadReopened and ThreadArchived); Archive done and quiet threads works
-- through it. The server reads the log once to fill it (Program.cs). A thread the timers archive says after how long, by which rule.
CREATE TABLE threads_to_archive (
  thread_id INTEGER PRIMARY KEY,
  done_at INTEGER,
  last_post_at INTEGER NOT NULL
);
CREATE INDEX threads_to_archive_done ON threads_to_archive(done_at) WHERE done_at IS NOT NULL;
CREATE INDEX threads_to_archive_quiet ON threads_to_archive(last_post_at) WHERE done_at IS NULL;
ALTER TABLE threads ADD COLUMN archived_after INTEGER;
