-- Automations' webhooks (ideas/automations, slice 4). An incoming webhook is an automation's own signed address (POST /hooks/{hook_id},
-- Standard Webhooks); its signing secret is kept encrypted in server_secrets, as model provider keys are, and shown once. A new secret
-- leaves the old one working for 24 hours. Each delivery is recorded: WebhookReceived (with its payload) or WebhookRefused (without).
-- Outgoing webhooks go only to the hosts an admin allows (the setting webhook_hosts), signed with the automation's own signing secret.
ALTER TABLE automations ADD COLUMN hook_id TEXT;                -- its incoming webhook's address, for a webhook trigger
ALTER TABLE automations ADD COLUMN old_secret_until INTEGER;    -- a replaced incoming secret works until then
CREATE UNIQUE INDEX automations_hook ON automations(hook_id) WHERE hook_id IS NOT NULL;

-- each delivery to an incoming webhook, newest last: what came, whether it matched, or why it was refused
CREATE TABLE automation_deliveries (
  position INTEGER PRIMARY KEY,              -- the WebhookReceived or WebhookRefused event's
  automation_id INTEGER NOT NULL,
  webhook_id TEXT,                           -- the sender's webhook-id: the same one again is the same delivery
  at INTEGER NOT NULL,
  state TEXT NOT NULL,                       -- received | refused
  matched INTEGER NOT NULL DEFAULT 0,        -- its conditions held, so it is a to-do item
  reason TEXT,                               -- a refusal's
  payload TEXT);                             -- JSON, for a received one only
CREATE INDEX automation_deliveries_automation ON automation_deliveries(automation_id, position);
CREATE UNIQUE INDEX automation_deliveries_id ON automation_deliveries(automation_id, webhook_id) WHERE state='received';

-- an outgoing webhook step's tries, for the run page
ALTER TABLE automation_run_steps ADD COLUMN tries INTEGER NOT NULL DEFAULT 0;
ALTER TABLE automation_run_steps ADD COLUMN last_try_at INTEGER;
