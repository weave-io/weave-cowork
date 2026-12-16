-- Private channels, group messages and off the record (Agents and Conversation; memory, slice 3).
--
-- A channel's own memory (memory-channel-{id}): what agents learned in a private channel, or a channel not everyone in its project may see, or
-- a group message. Seen only by the people who may see that channel. Like a person's, its texts never enter the event store: they are kept in
-- memory_texts with the channel they belong to, so forgetting one deletes it and nobody who left the channel can read it back from the events.
-- memory_texts gets a channel_id, and person_id may now be empty (a channel's text has no person).
CREATE TABLE memory_texts_new (
  memory_id TEXT PRIMARY KEY,
  person_id INTEGER,                           -- a person's memory: only they read it
  channel_id INTEGER,                          -- a channel's memory: only the people who may see the channel read it
  text TEXT NOT NULL,
  how TEXT);
INSERT INTO memory_texts_new(memory_id, person_id, text, how) SELECT memory_id, person_id, text, how FROM memory_texts;
DROP TABLE memory_texts;
ALTER TABLE memory_texts_new RENAME TO memory_texts;
CREATE INDEX memory_texts_person ON memory_texts(person_id);
CREATE INDEX memory_texts_channel ON memory_texts(channel_id);

-- Off the record (Conversation): whoever started the thread, or a lead, turned memory off for it (ThreadOffTheRecord, ThreadOnTheRecord).
-- Nothing new is saved from it while it's off; agents still start with what they know.
ALTER TABLE threads ADD COLUMN off_record_at INTEGER;
ALTER TABLE threads ADD COLUMN off_record_by INTEGER;
