-- A project's tools (access on demand, slice 4): the resources of the company's tool connections a lead picked for the project (a Linear
-- team), which its agents read without asking, and write without asking only when "Agents may write" is on. Standing access for tools,
-- built inline (AccessProjection) from Projects' ProjectToolAdded, ProjectToolWritesChanged and ProjectToolRemoved on project-{id}; a removed
-- connection takes its rows with it (ConnectionRemoved).
CREATE TABLE standing_tools (
  project_id INTEGER NOT NULL,
  connection_id INTEGER NOT NULL,
  resource TEXT NOT NULL,                      -- the tool's id for it (a Linear team's id)
  name TEXT NOT NULL,                          -- Checkout
  resource_key TEXT,                           -- LUM: what its issue identifiers start with
  writes INTEGER NOT NULL DEFAULT 0,           -- "Agents may write"
  added_by INTEGER, added_at INTEGER NOT NULL,
  PRIMARY KEY (project_id, connection_id, resource));
CREATE INDEX standing_tools_connection ON standing_tools(connection_id);
