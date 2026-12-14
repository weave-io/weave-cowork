-- Which build a sandbox's runner said it was when it connected (SandboxConnected's version; ideas/version-and-updates, decision 7), so Where agents
-- run flags a pool whose sandbox image is older than the server. runner_connected_at: when its runner last connected since the sandbox last
-- started or resumed (NULL: not since; each start may come from another image). NULL commit with a connection: a runner from before that
-- doesn't say its version.
ALTER TABLE sandboxes ADD COLUMN runner_connected_at INTEGER;
ALTER TABLE sandboxes ADD COLUMN runner_commit TEXT;
ALTER TABLE sandboxes ADD COLUMN runner_commit_date INTEGER;
ALTER TABLE sandboxes ADD COLUMN runner_workspace_view INTEGER;
