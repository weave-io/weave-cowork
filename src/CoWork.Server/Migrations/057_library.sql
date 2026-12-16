-- Library (docs/build/library.md, slice 2): the librarian role. Library's own views, built inline by LibraryProjection; filled at start-up by
-- replaying the log through it once (Program.cs), so an upgraded server has what a rebuild would give.

-- Project libraries: each project's library, on or off, who holds the librarian role, and who last changed it and when. A holder taken out of
-- the project or removed leaves the role vacant (holder_id NULL), and the view keeps who left and why until a lead gives the role again.
CREATE TABLE libraries (
  project_id INTEGER PRIMARY KEY,
  is_on INTEGER NOT NULL DEFAULT 0,
  holder_id INTEGER,                -- the team agent that holds the librarian role; NULL: vacant
  left_id INTEGER,                  -- vacant: the agent that held it
  left_why TEXT,                    -- vacant: 'removed' | 'left the project'
  changed_by INTEGER,               -- the lead who last turned it on or off or gave the role
  changed_at INTEGER
);

-- Library's view of the agents it may give the role to: team agents (and which is the built-in librarian), and the projects each is enabled
-- in. Built from Agents' and Projects' events, so Library decides from its own tables, never from theirs.
CREATE TABLE library_team_agents (
  agent_id INTEGER PRIMARY KEY,
  built_in TEXT                     -- 'librarian' for the built-in librarian
);
CREATE TABLE library_enabled (
  project_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  PRIMARY KEY (project_id, agent_id)
);

-- Agents: which agent is one CoWork knows how to make (AgentCreated.builtIn: 'librarian').
ALTER TABLE agents ADD COLUMN built_in TEXT;
