-- A thread's end (thread archive, 16 December 2026): Archive thread records ThreadArchived in thread-{root}, with who and why ("person"; the
-- timers add "done" and "quiet"). The thread projection keeps when, by whom and why; search marks an archived thread's documents and keeps
-- them. No thread was archived before, so both start empty.
ALTER TABLE threads ADD COLUMN archived_at INTEGER;
ALTER TABLE threads ADD COLUMN archived_by INTEGER;
ALTER TABLE threads ADD COLUMN archived_why TEXT;
ALTER TABLE search_docs ADD COLUMN archived INTEGER NOT NULL DEFAULT 0;
