-- Which build a personal agent's runner and a pool said they were when they last connected (RunnerConnected's and PoolConnected's version;
-- ideas/version-and-updates, decision 7): the commit, its date (ms) and, for a runner, the workspace view it answers. NULL commit: one from
-- before that doesn't say its version.
ALTER TABLE agents ADD COLUMN runner_commit TEXT;
ALTER TABLE agents ADD COLUMN runner_commit_date INTEGER;
ALTER TABLE agents ADD COLUMN runner_workspace_view INTEGER;
ALTER TABLE pools ADD COLUMN runner_commit TEXT;
ALTER TABLE pools ADD COLUMN runner_commit_date INTEGER;
