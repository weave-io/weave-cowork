-- Automations' runs, grouping and limits (ideas/automations, slice 2). A to-do item carries its grouping key (a value from the trigger post:
-- a commit-like word, or the author) and, for a post a run made, why it can't start one (the loop guard says so instead of saying nothing).
-- Every item becomes a run with a number: started (RunStarted), joined to the open run for its key (RunGrouped) or skipped (RunSkipped: the
-- hourly limit, or posted in one of its runs).
ALTER TABLE automation_todo ADD COLUMN key TEXT;
ALTER TABLE automation_todo ADD COLUMN skip TEXT;
ALTER TABLE automation_runs ADD COLUMN key TEXT;
ALTER TABLE automation_runs ADD COLUMN joined INTEGER;           -- a grouped run: the run it joined
CREATE INDEX automation_runs_key ON automation_runs(automation_id, key, started_at);
