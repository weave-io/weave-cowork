-- Your own memory (Agents; memory, slice 2): a person's layer (memory-person-{id}), private to them. Its texts never enter the event store:
-- memory_texts is written by Memory's commands in the same transaction as their events (it isn't a projection, so a rebuild keeps it), and
-- Forget deletes the row. Its events keep ids only. The projection copies a text into memories.text for reading, and blanks it on Forget.
CREATE TABLE memory_texts (
  memory_id TEXT PRIMARY KEY,
  person_id INTEGER NOT NULL,                  -- whose memory: only they read it
  text TEXT NOT NULL,
  how TEXT);
CREATE INDEX memory_texts_person ON memory_texts(person_id);

-- A person's memory marked "fine in shared threads" (off by default): loaded where others can talk to the agent, only in work they gave.
ALTER TABLE memories ADD COLUMN shared INTEGER NOT NULL DEFAULT 0;
-- state also: suggested (a lesson waiting for its person to keep it)

-- Where a person's memory was learned: the channels it came from, the thread's and any a side conversation was about or the agent read.
-- One marked fine in shared threads is loaded only where everyone who can talk to the agent may see all of them.
CREATE TABLE memory_sources (
  memory_id TEXT NOT NULL,
  channel_id INTEGER NOT NULL,
  PRIMARY KEY (memory_id, channel_id));

-- A person's switch, "What agents learn about you": keep (with Undo) | ask (ask me first, the default) | never.
CREATE TABLE memory_settings (
  person_id INTEGER PRIMARY KEY,
  learn TEXT NOT NULL);

-- What a harness session started with of one person's memory, in that person's stream (MemoryLoaded, ids only), so nobody else can count it.
CREATE TABLE memory_person_loads (
  thread_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  person_id INTEGER NOT NULL,
  ids TEXT NOT NULL,                           -- JSON array of memory ids
  tokens INTEGER NOT NULL,
  left_out INTEGER NOT NULL DEFAULT 0,
  loaded_at INTEGER NOT NULL,
  PRIMARY KEY (thread_id, agent_id, person_id));
