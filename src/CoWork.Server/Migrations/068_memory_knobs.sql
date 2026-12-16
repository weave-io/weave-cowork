-- Memory's knobs (Agents; memory, slice 4). Each is a view of its own event (MemoryServerSettingsChanged in memory-server,
-- MemoryProjectSettingsChanged in memory-project-{id}, MemoryAgentSettingsChanged in memory-agent-{id}); no row means the defaults.
CREATE TABLE memory_server_settings (
  id INTEGER PRIMARY KEY CHECK (id = 0),
  mode TEXT NOT NULL,          -- on | paused (kept, not used or saved) | off (everything forgotten; nothing used or saved)
  layers_off TEXT NOT NULL,    -- JSON array of the layers turned off for everyone (server, project, channel, agent, person); off forgets them
  budget INTEGER NOT NULL,     -- tokens a harness session starts with at most: 1000 | 2000 | 4000
  lifetime TEXT NOT NULL);     -- a learned memory lasts: doubling (7 days of use, doubling when learned again, up to 56) | 28 | forever
CREATE TABLE memory_project_settings (
  project_id INTEGER PRIMARY KEY,
  saves TEXT NOT NULL,         -- agents' memories: now (straight away, with Undo) | suggest (a lead keeps them) | off (not saved)
  edit TEXT NOT NULL);         -- who may edit or forget: anyone (in the project) | leads
CREATE TABLE memory_agent_settings (
  agent_id INTEGER PRIMARY KEY,
  starts_off TEXT NOT NULL,    -- JSON array of the layers it doesn't start with (person: whoever gave the work)
  may_save INTEGER NOT NULL);  -- whether it may save what it learns
