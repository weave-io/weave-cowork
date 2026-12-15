-- Task states (Agents, tasks-from-mentions): one row per task, one agent's work in one thread. An inline projection (TaskStates) of the task
-- streams (task-{thread}-{agent}) and of what the agent does in the thread. Filled at start-up by replaying the log through TaskStates once
-- (Program.cs), so an upgraded server has what a rebuild would give.
CREATE TABLE tasks (
  thread_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  state TEXT NOT NULL,              -- accepted | refused | working | waiting (on an ask) | done
  for_id INTEGER,                   -- the person it works for, who answers its asks
  post_id INTEGER,                  -- the post that gave it the work (or was refused)
  PRIMARY KEY (thread_id, agent_id)
);
