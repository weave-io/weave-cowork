-- Take reply (tasks-from-mentions): a reply a task took is TaskTookReply, in the task's stream, pointing at the post; Runners' Prompts to send
-- reads it beside the stored MessageDelivered events, so it gets the same index. Agent turns in a row per thread, for the 3-turn rule, are
-- Task states' (TaskStates), read once from the log at start-up (Program.cs).
CREATE INDEX events_took_agent ON events(json_extract(data, '$.agentId'), position) WHERE type = 'TaskTookReply';

CREATE TABLE task_threads (
  thread_id INTEGER PRIMARY KEY,
  agent_turns INTEGER NOT NULL      -- agent turns in a row since a person last posted in the thread
);
