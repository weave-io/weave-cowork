-- Memory (Agents; memory, slice 1): what agents carry from one thread to the next, in layers. This slice has two: a project's
-- (memory-project-{id}) and an agent's own (memory-agent-{id}). Memory layers is the view of MemorySaved, MemoryReplaced, MemoryEdited,
-- MemoryForgotten and MemoryRestored; days of use come from TaskAccepted; what a harness session started with from MemoryLoaded.
CREATE TABLE memories (
  id TEXT PRIMARY KEY,                         -- mem-…
  layer TEXT NOT NULL,                         -- project | agent
  owner_id INTEGER NOT NULL,                   -- the project's id, or the agent's
  kind TEXT NOT NULL,                          -- told (by a person) | learned (by an agent)
  text TEXT NOT NULL,
  how TEXT,                                    -- how whoever saved it knows
  saved_by INTEGER NOT NULL,                   -- the member who saved it: an agent, or a person on the memory page
  told_by INTEGER,                             -- a told memory: the person who said it
  thread_id INTEGER, channel_id INTEGER,       -- where it was learned (none from the memory page)
  post_id INTEGER,                             -- its card in that thread
  lifetime INTEGER,                            -- learned: days of use it lasts (7, doubling when learned again, up to 56); told: none
  relearned INTEGER NOT NULL DEFAULT 0,        -- how many times the lesson was learned again
  since INTEGER NOT NULL,                      -- when its days of use start counting: saved, edited or learned again
  uses INTEGER NOT NULL DEFAULT 0,             -- how many harness sessions started with it
  state TEXT NOT NULL DEFAULT 'kept',          -- kept | forgotten | replaced
  replaced_by TEXT,
  changed_by INTEGER, changed_at INTEGER,      -- the last edit, forget or restore
  created_at INTEGER NOT NULL);
CREATE INDEX memories_layer ON memories(layer, owner_id, state);

-- Days of use: the days (UTC, yyyy-mm-dd) a task started in a layer.
CREATE TABLE memory_days (
  layer TEXT NOT NULL,
  owner_id INTEGER NOT NULL,
  day TEXT NOT NULL,
  PRIMARY KEY (layer, owner_id, day));

-- What a harness session started with: one agent in one thread, frozen at its first turn there (MemoryLoaded, ids only).
CREATE TABLE memory_loads (
  thread_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  ids TEXT NOT NULL,                           -- JSON array of memory ids, in the order they went in
  tokens INTEGER NOT NULL,
  left_out INTEGER NOT NULL DEFAULT 0,         -- memories that didn't fit the budget
  loaded_at INTEGER NOT NULL,
  PRIMARY KEY (thread_id, agent_id));
