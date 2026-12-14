-- Hosting: the step an update is on (UpdateStepReached), its number out of how many, and since when, for Updates while it runs
-- (ideas/version-and-updates, mockups/cowork/updates.html step 3, "Updating now").
ALTER TABLE hosting_updates ADD COLUMN step_number INTEGER;
ALTER TABLE hosting_updates ADD COLUMN step_of INTEGER;
ALTER TABLE hosting_updates ADD COLUMN step_at INTEGER;
