-- Model providers (slice 1 of harness sign-in; docs/build/model-providers.md): any number of model providers, each in model-provider-{id}
-- (ModelProviderAdded, ModelProviderEdited, ModelProviderChecked, ModelProviderRemoved), each with its own key in server_secrets. The one
-- provider set before there were several (ModelProviderSet, in the "server" stream) is read as provider 1, whose key stays 'model_api_key'.

-- Server settings → Models: each provider, its last check and its models; never its key
CREATE TABLE model_providers (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  kind TEXT NOT NULL,                          -- anthropic, openai, anthropic-compatible, openai-compatible, github-copilot
  name TEXT,                                   -- what the admin called it; null for provider 1 when it came from ModelProviderSet
  base_url TEXT NOT NULL DEFAULT '',           -- the address an "…-compatible" kind is called at
  added_by INTEGER, added_at INTEGER NOT NULL DEFAULT 0,
  checked_at INTEGER, works INTEGER,           -- the last check, null until there is one (or since it was changed)
  check_error TEXT,                            -- what the provider said when it didn't work
  models TEXT,                                 -- its models as of the last check that listed them (a JSON array)
  removed INTEGER NOT NULL DEFAULT 0);

-- Agents' models: the gateway's own view of each team agent (its provider and model), from AgentCreated and AgentEdited, instead of reading
-- Agents' table. provider_id is null until the agent has one: an agent from before there were several gets the first provider added.
CREATE TABLE agent_models (
  agent_id INTEGER PRIMARY KEY,
  provider_id INTEGER,
  model TEXT);

-- what's already there: the provider ModelProviderSet set becomes provider 1, and every team agent points at it
INSERT INTO model_providers(id, kind, base_url)
  SELECT 1, value, COALESCE((SELECT value FROM settings WHERE key='model_base_url'), '') FROM settings WHERE key='model_provider' AND value<>'';
INSERT INTO agent_models(agent_id, provider_id, model)
  SELECT a.member_id, (SELECT id FROM model_providers WHERE id=1), a.model FROM agents a JOIN members m ON m.id=a.member_id
  WHERE a.placement='pool' AND m.removed=0;
DELETE FROM settings WHERE key IN ('model_provider', 'model_base_url');
