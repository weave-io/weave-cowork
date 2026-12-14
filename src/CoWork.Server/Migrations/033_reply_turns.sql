-- The turn an agent's reply belongs to (AgentReplied's correlation), so the reply that ends a team agent's turn can say what answered it:
-- "Claude Code · claude-sonnet-5-5 · 41k tokens" (docs/build/model-providers.md, step 6 of mockups/cowork/model-providers.html).
-- Replies from before have none and say nothing.
ALTER TABLE posts ADD COLUMN turn TEXT;
