-- Access (access on demand, slice 3; docs/architecture/model/contexts/connections.c4): one task's permission to use one resource, read or
-- write, through one connection, until the task ends. Views built inline from the access-{thread}-{agent} streams (AccessRequested,
-- AccessGranted, AccessRefused, AccessEnded), the asks' answers (PermissionGranted, PermissionDenied), ThreadResolved and ConnectionRemoved,
-- and Projects' WorkspaceAdded and WorkspaceRemoved.

-- Access per task, and Access waiting for an answer: one row per request
CREATE TABLE task_access (
  request_id TEXT PRIMARY KEY,
  thread_id INTEGER NOT NULL, agent_id INTEGER NOT NULL,
  connection_id INTEGER,                       -- null: no connection reaches the resource (refused)
  resource TEXT NOT NULL,                      -- lumen-labs/checkout-app
  level TEXT NOT NULL,                         -- read, write
  why TEXT, cause TEXT,                        -- cause: tool (cowork_request_access) or git (the git proxy)
  state TEXT NOT NULL,                         -- asking, granted, refused, ended
  because TEXT,                                -- granted: standing or asked; refused: unreachable, denied, ended
  scope TEXT,                                  -- granted: task or project
  ask_post_id INTEGER,                         -- the ask's card in the thread
  answer TEXT, answered_by INTEGER,            -- the ask's answer (task, project, deny) and who gave it, until it is decided
  decided_by INTEGER, decided_at INTEGER,
  task_over INTEGER NOT NULL DEFAULT 0,        -- the thread was resolved
  connection_gone INTEGER NOT NULL DEFAULT 0,  -- the connection was removed
  behalf INTEGER,                              -- whom the agent was working for
  requested_at INTEGER NOT NULL, ended_at INTEGER,
  ended_because TEXT);                         -- resolved (the thread), disconnected (the connection removed)
CREATE INDEX task_access_task ON task_access(thread_id, agent_id);
CREATE INDEX task_access_ask ON task_access(ask_post_id);

-- Standing access: the repositories a project's leads picked, which its agents use without asking (from Projects' WorkspaceAdded)
CREATE TABLE standing_access (
  project_id INTEGER NOT NULL, workspace_id INTEGER NOT NULL,
  host TEXT NOT NULL, resource TEXT NOT NULL,
  PRIMARY KEY (project_id, workspace_id));
