-- Continue in a new thread (thread archive, slice 5, 16 December 2026): a post in an archived thread's channel opens a thread that continues it,
-- and its ThreadStarted says which (continues: the archived thread's root). The thread projection keeps it, so the new thread can quote the
-- archived one's outcome and the archived thread can say where it was continued. No thread continued another before, so it starts empty.
ALTER TABLE threads ADD COLUMN continues INTEGER;
CREATE INDEX IF NOT EXISTS threads_continues ON threads(continues) WHERE continues IS NOT NULL;
