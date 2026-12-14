-- Git on demand (access on demand, slice 3). A project's repository says whether its threads start with it ("Start threads with it",
-- Projects' RepositoryStartChanged): on, today's behaviour, the thread's workspace starts with the repository on its own branch; off, the
-- workspace starts empty and the agent clones it through the git proxy when it needs it. Every repository from before starts threads.
ALTER TABLE workspaces ADD COLUMN starts_threads INTEGER NOT NULL DEFAULT 1;

-- The branches a task pushed through the git proxy (Connections' BranchPushed): which repository, branch and commit, and whom the agent
-- was working for.
CREATE TABLE task_pushes (
  position INTEGER PRIMARY KEY,                -- BranchPushed's
  thread_id INTEGER NOT NULL, agent_id INTEGER NOT NULL,
  connection_id INTEGER, resource TEXT NOT NULL, branch TEXT NOT NULL, commit_id TEXT NOT NULL,
  asked_by INTEGER, at INTEGER NOT NULL);
CREATE INDEX task_pushes_task ON task_pushes(thread_id, agent_id);
