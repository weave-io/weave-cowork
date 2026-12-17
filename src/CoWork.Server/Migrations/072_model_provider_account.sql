-- Your Copilot plan, on this machine (decided 17 December 2026): a check of a kind that reads a sign-in on the server's machine records whose
-- account it is and its plan (ModelProviderChecked.account, .plan), so Server settings → Models and People say whose plan the team agents spend.
-- Providers checked before have none until they're checked again.
ALTER TABLE model_providers ADD COLUMN account TEXT;
ALTER TABLE model_providers ADD COLUMN plan TEXT;
