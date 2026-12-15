-- Automations' pause (ideas/automations, agreed with the prototype): an automation whose agent can no longer take work in the project (taken
-- out of it, or removed) is paused (AutomationPaused, with why), and stays paused until a lead turns it on again once it's fixed.
ALTER TABLE automations ADD COLUMN paused_why TEXT;
ALTER TABLE automations ADD COLUMN paused_at INTEGER;
